using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Stripe;
using System.Text;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;

namespace ThreeDPrintStore.Controllers;

[Authorize(Policy = "Admin")]
public class OrderController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;
    public OrderController(ApplicationDbContext db, IConfiguration configuration, IEmailService emailService) 
        => (_db, _configuration, _emailService) = (db, configuration, emailService);

    [HttpGet]
    public async Task<IActionResult> Index() => View(await _db.Orders.AsNoTracking().Include(o => o.Items)
        .Include(o => o.Notifications).OrderByDescending(o => o.CreatedAtUtc).ToListAsync());

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var order = await _db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Include(o => o.Notifications)
            .FirstOrDefaultAsync(o => o.Id == id);
        return order == null ? NotFound() : View(order);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(int id, OrderStatus newStatus, string? trackingNumber, string? carrier)
    {
        var order = await _db.Orders.FirstOrDefaultAsync(o => o.Id == id);
        if (order == null) return NotFound();

        // Validate tracking info for Shipped status
        trackingNumber = trackingNumber?.Trim();
        if (newStatus == OrderStatus.Shipped)
        {
            if (carrier == null || !Carriers.All.Contains(carrier))
                return BadRequest("A valid carrier is required for shipped orders.");
            if (string.IsNullOrEmpty(trackingNumber) || trackingNumber.Length > 255)
                return BadRequest("A tracking number of at most 255 characters is required.");
        }

        // Validate status transition
        if (!IsValidTransition(order.Status, newStatus))
            return BadRequest($"Cannot transition from {order.Status} to {newStatus}.");

        await using var transaction = await _db.Database.BeginTransactionAsync();

        // Update order status and timestamp
        order.Status = newStatus;
        order.UpdatedAtUtc = DateTime.UtcNow;

        // Handle status-specific updates and create email notifications
        if (newStatus == OrderStatus.Paid)
        {
            // Only reachable from PendingPayment (see IsValidTransition), so stock is deducted once.
            // Mirrors the deduction in StripeWebhookService.
            var items = await _db.OrderItems.Where(i => i.OrderId == id).ToListAsync();
            foreach (var item in items)
            {
                await _db.ProductInventories
                    .Where(p => p.ProductId == item.ProductId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.QuantityAvailable, p => p.QuantityAvailable - item.Quantity)
                        .SetProperty(p => p.QuantitySold, p => p.QuantitySold + item.Quantity)
                        .SetProperty(p => p.LastUpdatedUtc, DateTime.UtcNow));
            }

            _db.OrderNotifications.Add(new OrderNotification { OrderId = id, Kind = "StatusNotification" });
        }
        else if (newStatus == OrderStatus.Shipped)
        {
            order.TrackingNumber = trackingNumber;
            order.ShippingCarrier = carrier;
            order.ShippedAtUtc = DateTime.UtcNow;
            _db.OrderNotifications.Add(new OrderNotification { OrderId = id, Kind = "StatusNotification" });
        }
        else if (newStatus == OrderStatus.Completed)
        {
            order.DeliveredAtUtc = DateTime.UtcNow;
            _db.OrderNotifications.Add(new OrderNotification { OrderId = id, Kind = "StatusNotification" });
        }
        else if (newStatus == OrderStatus.Cancelled || newStatus == OrderStatus.Refunded)
        {
            order.CancelledAtUtc = DateTime.UtcNow;
            if (newStatus == OrderStatus.Refunded)
                order.RefundedAtUtc = DateTime.UtcNow;
        }

        // Mirror status to PrintRequest if applicable
        if (order.PrintRequestId.HasValue)
        {
            QuoteStatus? quoteStatus = newStatus switch
            {
                OrderStatus.Processing => QuoteStatus.InProduction,
                OrderStatus.Shipped => QuoteStatus.Shipped,
                OrderStatus.Cancelled => QuoteStatus.Cancelled,
                OrderStatus.Refunded => QuoteStatus.Cancelled,
                _ => null
            };
            if (quoteStatus.HasValue)
                await MirrorRequestStatus(id, quoteStatus.Value);
        }

        _db.Orders.Update(order);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, OrderStatus status, string? trackingNumber, string? carrier)
    {
        // Legacy action for backward compatibility
        if (status != OrderStatus.Processing && status != OrderStatus.Shipped) return BadRequest();
        return await UpdateStatus(id, status, trackingNumber, carrier);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Deliver(int id)
    {
        // Legacy action - redirect to new UpdateStatus
        return await UpdateStatus(id, OrderStatus.Completed, null, null);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id);
        if (order == null) return NotFound();

        // Check if order can be cancelled
        var canBeCancelled = order.Status is OrderStatus.PendingPayment or OrderStatus.Paid or OrderStatus.Processing;
        if (!canBeCancelled)
            return BadRequest("Only pending, paid, or processing orders can be cancelled.");

        // Handle refund if payment exists
        if (!string.IsNullOrEmpty(order.StripePaymentIntentId))
        {
            try
            {
                var refund = await CreateRefundAsync(order);
                if (refund.Status is "failed" or "canceled")
                    return StatusCode(502, "Refund failed; order not cancelled.");
            }
            catch (StripeException)
            {
                return StatusCode(502, "Refund failed; order not cancelled.");
            }
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var changed = await _db.Orders.Where(o => o.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrderStatus.Cancelled)
                .SetProperty(o => o.CancelledAtUtc, DateTime.UtcNow)
                .SetProperty(o => o.UpdatedAtUtc, DateTime.UtcNow));
        if (changed == 1)
        {
            await MirrorRequestStatus(id, QuoteStatus.Cancelled);
            _db.OrderNotifications.Add(new OrderNotification { OrderId = id, Kind = "Cancellation" });
        }
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Index));
    }

    private static bool IsValidTransition(OrderStatus current, OrderStatus next)
    {
        return (current, next) switch
        {
            // From PendingPayment
            (OrderStatus.PendingPayment, OrderStatus.Paid) => true,
            (OrderStatus.PendingPayment, OrderStatus.Cancelled) => true,

            // From Paid
            (OrderStatus.Paid, OrderStatus.Processing) => true,
            (OrderStatus.Paid, OrderStatus.Cancelled) => true,

            // From Processing
            (OrderStatus.Processing, OrderStatus.Shipped) => true,
            (OrderStatus.Processing, OrderStatus.Cancelled) => true,

            // From Shipped
            (OrderStatus.Shipped, OrderStatus.Completed) => true,

            // Any status can be refunded
            (_, OrderStatus.Refunded) when current != OrderStatus.Refunded => true,

            // No other transitions allowed
            _ => false
        };
    }

    private Task MirrorRequestStatus(int orderId, QuoteStatus status) =>
        _db.PrintRequests.Where(r => _db.Orders.Any(o => o.Id == orderId && o.PrintRequestId == r.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status));

    protected virtual Task<Refund> CreateRefundAsync(Order order) =>
        new RefundService().CreateAsync(new RefundCreateOptions { PaymentIntent = order.StripePaymentIntentId },
            new RequestOptions { IdempotencyKey = $"order-refund-{order.Id}" });

    // Import this file into Stamps.com (Mail/Batch import) to print labels for orders awaiting shipment.
    [HttpGet]
    public async Task<IActionResult> ExportShipments()
    {
        var orders = await _db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.Processing)
            .OrderBy(o => o.Id).ToListAsync();
        var sb = new StringBuilder("OrderID,Name,Address1,Address2,City,State,Zip,Country,Email,Items\r\n");
        foreach (var o in orders)
        {
            string a1 = "", a2 = "", city = "", state = "", zip = "", country = "US";
            if (!string.IsNullOrEmpty(o.ShippingAddress))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(o.ShippingAddress);
                    string Get(string n) => doc.RootElement.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
                    a1 = Get("line1"); a2 = Get("line2"); city = Get("city"); state = Get("state"); zip = Get("postal_code"); country = Get("country");
                }
                catch (System.Text.Json.JsonException) { }
            }
            var items = string.Join("; ", o.Items.Select(i => $"{i.Quantity}x {i.Name}"));
            sb.AppendLine(string.Join(",", new[] { o.Id.ToString(), o.ShippingName, a1, a2, city, state, zip, country, o.CustomerEmail, items }.Select(Csv)));
        }
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "shipments.csv");
    }

    // Prefixing risky leading characters prevents spreadsheet formula injection from customer-supplied text.
    private static string Csv(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RetryNotification(int id)
    {
        if (!await _db.OrderNotifications.AnyAsync(n => n.Id == id)) return NotFound();
        await new OrderNotificationSender(_db, _configuration, _emailService).SendAsync(id);
        return RedirectToAction(nameof(Index));
    }
}

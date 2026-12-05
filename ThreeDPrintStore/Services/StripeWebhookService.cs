using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Stripe.Checkout;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services;

/// <summary>
/// Handles Stripe webhook events with idempotency protection and comprehensive logging.
/// Processes payment success events and updates order/quote status accordingly.
/// </summary>
public class StripeWebhookService
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<StripeWebhookService> _logger;

    public StripeWebhookService(ApplicationDbContext db, ILogger<StripeWebhookService> logger)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Process a Stripe webhook event with idempotency.
    /// Returns true if event was processed, false if already processed or not applicable.
    /// </summary>
    public async Task<bool> ProcessWebhookEventAsync(Event stripeEvent)
    {
        if (stripeEvent == null)
            throw new ArgumentNullException(nameof(stripeEvent));

        try
        {
            // Check if this event was already processed (idempotency)
            var existingEvent = await _db.StripeWebhookEvents
                .FirstOrDefaultAsync(e => e.StripeEventId == stripeEvent.Id);

            if (existingEvent != null && existingEvent.Status == "Processed")
            {
                _logger.LogInformation("Stripe webhook event {EventId} already processed, skipping.", stripeEvent.Id);
                return false;
            }

            // Create or update webhook event log
            var webhookEvent = existingEvent ?? new StripeWebhookEvent
            {
                StripeEventId = stripeEvent.Id,
                ReceivedAtUtc = DateTime.UtcNow
            };

            webhookEvent.EventType = stripeEvent.Type;
            webhookEvent.ProcessingAttempts++;
            webhookEvent.Payload = JsonSerializer.Serialize(stripeEvent.Data.Object);
            webhookEvent.Status = "Pending";
            webhookEvent.ErrorMessage = null;
            if (existingEvent == null)
                _db.StripeWebhookEvents.Add(webhookEvent);
            await _db.SaveChangesAsync();

            // Handle payment success events
            if ((stripeEvent.Type == "checkout.session.completed" || 
                 stripeEvent.Type == "checkout.session.async_payment_succeeded") &&
                stripeEvent.Data.Object is Session session && 
                session.PaymentStatus == "paid" &&
                session.Mode == "payment" && 
                session.Currency == "usd" && 
                !string.IsNullOrWhiteSpace(session.PaymentIntentId))
            {
                webhookEvent.PaymentIntentId = session.PaymentIntentId;
                webhookEvent.SessionId = session.Id;

                // Handle order payment
                if (session.Metadata != null && session.Metadata.TryGetValue("order_id", out var orderId) && 
                    int.TryParse(orderId, out var id))
                {
                    webhookEvent.OrderId = id;
                    var success = await ProcessOrderPaymentAsync(session, id, webhookEvent);
                    if (success)
                    {
                        webhookEvent.Status = "Processed";
                        webhookEvent.ProcessedAtUtc = DateTime.UtcNow;
                        _logger.LogInformation("Order {OrderId} payment processed successfully from webhook event {EventId}.", 
                            id, stripeEvent.Id);
                    }
                    else
                    {
                        webhookEvent.Status = "Failed";
                        _logger.LogWarning("Failed to process order {OrderId} payment from webhook event {EventId}.", 
                            id, stripeEvent.Id);
                    }
                    await _db.SaveChangesAsync();
                    return success;
                }

                // Handle quote/print request payment
                if (session.Metadata != null &&
                    (session.Metadata.TryGetValue("request_id", out var requestId) || 
                     session.Metadata.TryGetValue("PrintRequestId", out requestId)) &&
                    int.TryParse(requestId, out var requestNumber))
                {
                    webhookEvent.PrintRequestId = requestNumber;
                    var success = await ProcessQuotePaymentAsync(session, requestNumber, webhookEvent);
                    if (success)
                    {
                        webhookEvent.Status = "Processed";
                        webhookEvent.ProcessedAtUtc = DateTime.UtcNow;
                        _logger.LogInformation("Print request {RequestId} payment processed successfully from webhook event {EventId}.", 
                            requestNumber, stripeEvent.Id);
                    }
                    else
                    {
                        webhookEvent.Status = "Failed";
                        _logger.LogWarning("Failed to process print request {RequestId} payment from webhook event {EventId}.", 
                            requestNumber, stripeEvent.Id);
                    }
                    await _db.SaveChangesAsync();
                    return success;
                }
            }

            // Save webhook event log regardless of processing result
            var isPaymentEvent = stripeEvent.Type is "checkout.session.completed" or "checkout.session.async_payment_succeeded";
            webhookEvent.Status = isPaymentEvent ? "Failed" : "Processed";
            webhookEvent.ProcessedAtUtc = isPaymentEvent ? null : DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return false; // Event type not applicable for processing
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception processing Stripe webhook event {EventId}.", stripeEvent?.Id ?? "unknown");
            
            // Log error in webhook event
            var eventId = stripeEvent?.Id;
            if (!string.IsNullOrEmpty(eventId))
            {
                var failedEvent = await _db.StripeWebhookEvents
                    .FirstOrDefaultAsync(e => e.StripeEventId == eventId);
                
                if (failedEvent != null)
                {
                    failedEvent.Status = "Failed";
                    failedEvent.ErrorMessage = ex.Message;
                    _db.StripeWebhookEvents.Update(failedEvent);
                    await _db.SaveChangesAsync();
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Process order payment success: update status to Paid, save payment info, deduct inventory.
    /// </summary>
    private async Task<bool> ProcessOrderPaymentAsync(Session session, int orderId, StripeWebhookEvent webhookEvent)
    {
        var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null)
        {
            _logger.LogWarning("Order {OrderId} not found for payment processing.", orderId);
            webhookEvent.ErrorMessage = $"Order {orderId} not found";
            return false;
        }

        // Validate session matches order
        if (!session.Metadata.TryGetValue("order_token", out var token) || token != order.CheckoutToken)
        {
            _logger.LogWarning("Stripe checkout token mismatch for order {OrderId}.", orderId);
            webhookEvent.ErrorMessage = "Checkout token mismatch";
            return false;
        }

        if (order.StripeSessionId != null && order.StripeSessionId != session.Id)
        {
            _logger.LogWarning("Stripe session ID mismatch for order {OrderId}.", orderId);
            webhookEvent.ErrorMessage = "Session ID mismatch";
            return false;
        }

        if (session.AmountTotal != order.TotalCents || session.Currency != order.Currency)
        {
            _logger.LogWarning("Stripe amount or currency mismatch for order {OrderId}. Expected {ExpectedAmount} {ExpectedCurrency}, got {ActualAmount} {ActualCurrency}.", 
                orderId, order.TotalCents, order.Currency, session.AmountTotal, session.Currency);
            webhookEvent.ErrorMessage = "Amount or currency mismatch";
            return false;
        }

        // If already paid, consider it successful (idempotent)
        if (order.Status != OrderStatus.PendingPayment)
        {
            _logger.LogInformation("Order {OrderId} already has status {Status}, skipping payment processing.", orderId, order.Status);
            return true;
        }

        // Validate shipping details
        var shipping = session.CollectedInformation?.ShippingDetails;
        var email = session.CustomerDetails?.Email;
        if (string.IsNullOrWhiteSpace(email) || shipping?.Address == null || shipping.Address.Country != "US")
        {
            _logger.LogWarning("Stripe checkout missing US shipping details or customer email for order {OrderId}.", orderId);
            webhookEvent.ErrorMessage = "Missing US shipping details or email";
            return false;
        }

        var address = JsonSerializer.Serialize(shipping.Address);

        // Use transaction for atomicity
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var changed = await _db.Orders
                .Where(o => o.Id == orderId && o.Status == OrderStatus.PendingPayment &&
                            o.CheckoutToken == token && 
                            (o.StripeSessionId == null || o.StripeSessionId == session.Id))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Status, OrderStatus.Paid)
                    .SetProperty(o => o.StripeSessionId, session.Id)
                    .SetProperty(o => o.StripePaymentIntentId, session.PaymentIntentId)
                    .SetProperty(o => o.CustomerEmail, email)
                    .SetProperty(o => o.ShippingName, shipping.Name)
                    .SetProperty(o => o.ShippingAddress, address)
                    .SetProperty(o => o.UpdatedAtUtc, DateTime.UtcNow));

            if (changed != 1)
            {
                _logger.LogWarning("Failed to update order {OrderId} status to Paid. Rows affected: {RowsAffected}", orderId, changed);
                webhookEvent.ErrorMessage = $"Update failed: {changed} rows affected";
                await transaction.RollbackAsync();
                return false;
            }

            // Deduct inventory for each order item
            var items = await _db.OrderItems.Where(i => i.OrderId == orderId).ToListAsync();
            foreach (var item in items)
            {
                if (order.PrintRequestId != null) continue;
                var inventoryUpdated = await _db.ProductInventories
                    .Where(p => p.ProductId == item.ProductId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.QuantityAvailable, p => p.QuantityAvailable - item.Quantity)
                        .SetProperty(p => p.QuantitySold, p => p.QuantitySold + item.Quantity)
                        .SetProperty(p => p.LastUpdatedUtc, DateTime.UtcNow));

                if (inventoryUpdated != 1)
                {
                    _logger.LogWarning("Failed to update inventory for product {ProductId} when processing order {OrderId}.", 
                        item.ProductId, orderId);
                }
            }

            // If order is linked to a print request, mark it as paid
            if (order.PrintRequestId != null)
            {
                await _db.PrintRequests
                    .Where(r => r.Id == order.PrintRequestId)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, QuoteStatus.Paid));
            }

            // Create confirmation notification
            _db.OrderNotifications.Add(new OrderNotification 
            { 
                OrderId = orderId, 
                Kind = "Confirmation",
                CreatedAtUtc = DateTime.UtcNow
            });

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger.LogInformation("Successfully processed payment for order {OrderId}. Payment Intent: {PaymentIntentId}", 
                orderId, session.PaymentIntentId);
            return true;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Transaction failed while processing order {OrderId} payment.", orderId);
            webhookEvent.ErrorMessage = ex.Message;
            throw;
        }
    }

    /// <summary>
    /// Process print quote payment success: update status to Paid and save payment intent ID.
    /// </summary>
    private async Task<bool> ProcessQuotePaymentAsync(Session session, int requestId, StripeWebhookEvent webhookEvent)
    {
        var request = await _db.PrintRequests
            .AsNoTracking()
            .Include(r => r.Quote)
            .FirstOrDefaultAsync(r => r.Id == requestId);

        if (request?.Quote == null)
        {
            _logger.LogWarning("Print request {RequestId} or quote not found for payment processing.", requestId);
            webhookEvent.ErrorMessage = $"Print request {requestId} not found";
            return false;
        }

        // Validate quote ID if provided in metadata
        if (session.Metadata.TryGetValue("quote_id", out var quoteId))
        {
            if (!int.TryParse(quoteId, out var parsedQuoteId) || parsedQuoteId != request.Quote.Id)
            {
                _logger.LogWarning("Quote ID mismatch for print request {RequestId}.", requestId);
                webhookEvent.ErrorMessage = "Quote ID mismatch";
                return false;
            }
        }

        // Validate amount
        var expectedAmount = (long)Math.Round(request.Quote.FinalTotalPrice * 100);
        if (session.AmountTotal != expectedAmount)
        {
            _logger.LogWarning("Stripe amount mismatch for quote. Expected {ExpectedAmount}, got {ActualAmount}.", 
                expectedAmount, session.AmountTotal);
            webhookEvent.ErrorMessage = "Amount mismatch";
            return false;
        }

        // If already paid or in production, consider it successful
        if (request.Status is QuoteStatus.Paid or QuoteStatus.InProduction or QuoteStatus.Shipped or QuoteStatus.Cancelled)
        {
            _logger.LogInformation("Print request {RequestId} already has status {Status}, skipping payment processing.", 
                requestId, request.Status);
            return true;
        }

        // Update print request status to Paid and save payment intent ID on quote
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var changed = await _db.PrintRequests
                .Where(r => r.Id == requestId &&
                            (r.Status == QuoteStatus.QuoteSent || r.Status == QuoteStatus.PendingReview))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, QuoteStatus.Paid));

            if (changed != 1)
            {
                _logger.LogWarning("Failed to update print request {RequestId} status to Paid. Rows affected: {RowsAffected}", 
                    requestId, changed);
                webhookEvent.ErrorMessage = $"Update failed: {changed} rows affected";
                await transaction.RollbackAsync();
                return false;
            }

            // Save payment intent ID on associated quote
            await _db.PrintQuotes
                .Where(q => q.Id == request.Quote.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(q => q.StripePaymentIntentId, session.PaymentIntentId));

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger.LogInformation("Successfully processed payment for print request {RequestId}. Payment Intent: {PaymentIntentId}", 
                requestId, session.PaymentIntentId);
            return true;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Transaction failed while processing print request {RequestId} payment.", requestId);
            webhookEvent.ErrorMessage = ex.Message;
            throw;
        }
    }
}

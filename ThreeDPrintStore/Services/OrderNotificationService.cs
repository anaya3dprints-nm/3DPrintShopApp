using Microsoft.EntityFrameworkCore;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services;

public sealed record OrderNotificationSendResult(bool Sent, bool AlreadySent, string? Error);

public class OrderNotificationService
{
    private static readonly TimeSpan SendingLease = TimeSpan.FromMinutes(5);
    private readonly ApplicationDbContext _db;
    private readonly IEmailService _emailService;
    private readonly ILogger<OrderNotificationService> _logger;

    public OrderNotificationService(
        ApplicationDbContext db,
        IEmailService emailService,
        ILogger<OrderNotificationService> logger)
        => (_db, _emailService, _logger) = (db, emailService, logger);

    public async Task<OrderNotificationSendResult> SendAsync(int id)
    {
        var now = DateTime.UtcNow;
        var leaseUntil = now + SendingLease;
        var claimed = await _db.OrderNotifications
            .Where(n => n.Id == id && n.SentAtUtc == null &&
                        (n.NextAttemptAtUtc == null || n.NextAttemptAtUtc <= now) &&
                        (n.SendingUntilUtc == null || n.SendingUntilUtc < now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(n => n.SendingUntilUtc, leaseUntil)
                .SetProperty(n => n.Attempts, n => n.Attempts + 1));
        if (claimed == 0)
        {
            var existing = await _db.OrderNotifications.AsNoTracking()
                .Where(n => n.Id == id)
                .Select(n => new { n.SentAtUtc, n.LastError })
                .SingleOrDefaultAsync();
            return existing == null
                ? new OrderNotificationSendResult(false, false, "Notification record was not found.")
                : existing.SentAtUtc.HasValue
                    ? new OrderNotificationSendResult(false, true, null)
                    : new OrderNotificationSendResult(false, false, existing.LastError);
        }

        var notification = await _db.OrderNotifications.Include(n => n.Order)
            .SingleAsync(n => n.Id == id);
        var status = GetStatus(notification);
        try
        {
            if (string.IsNullOrWhiteSpace(notification.Order.CustomerEmail))
                throw new InvalidOperationException("The order has no customer email address.");
            await _emailService.SendOrderStatusNotificationAsync(notification.Order, status);
        }
        catch (Exception ex)
        {
            var error = $"{ex.GetType().Name}: {ex.Message}";
            if (error.Length > 500) error = error[..500];
            _logger.LogWarning(ex, "Email notification {NotificationId} for order {OrderId} failed.",
                id, notification.OrderId);

            var nextAttempt = DateTime.UtcNow.AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(notification.Attempts, 6))));
            await _db.OrderNotifications.Where(n => n.Id == id && n.SendingUntilUtc == leaseUntil)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.SendingUntilUtc, (DateTime?)null)
                    .SetProperty(n => n.NextAttemptAtUtc, nextAttempt)
                    .SetProperty(n => n.LastError, error));
            return new OrderNotificationSendResult(false, false, error);
        }

        var sentAt = DateTime.UtcNow;
        await _db.OrderNotifications.Where(n => n.Id == id && n.SendingUntilUtc == leaseUntil)
            .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.SentAtUtc, sentAt)
                    .SetProperty(n => n.SendingUntilUtc, (DateTime?)null)
                    .SetProperty(n => n.NextAttemptAtUtc, (DateTime?)null)
                    .SetProperty(n => n.LastError, (string?)null));
        return new OrderNotificationSendResult(true, false, null);
    }

    private static OrderStatus GetStatus(OrderNotification notification)
    {
        if (notification.Kind.StartsWith("Status:", StringComparison.Ordinal) &&
            Enum.TryParse<OrderStatus>(notification.Kind["Status:".Length..], out var status) &&
            status is OrderStatus.Paid or OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Completed
                or OrderStatus.Cancelled or OrderStatus.Refunded)
            return status;

        return notification.Kind switch
        {
            "Confirmation" => OrderStatus.Paid,
            "Production" => OrderStatus.Processing,
            "Cancellation" => OrderStatus.Cancelled,
            "StatusNotification" => notification.Order.Status,
            _ => throw new InvalidOperationException($"Unsupported order notification type '{notification.Kind}'.")
        };
    }
}

using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Services;

namespace ThreeDPrintStore.Services;

public class OrderNotificationSender
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;

    public OrderNotificationSender(ApplicationDbContext db, IConfiguration configuration, IEmailService emailService) 
        => (_db, _configuration, _emailService) = (db, configuration, emailService);

    public async Task<bool> SendAsync(int id)
    {
        var now = DateTime.UtcNow;
        var claimed = await _db.OrderNotifications.Where(n => n.Id == id && n.SentAtUtc == null &&
                (n.SendingUntilUtc == null || n.SendingUntilUtc < now))
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.SendingUntilUtc, now.AddMinutes(5))
                .SetProperty(n => n.Attempts, n => n.Attempts + 1));
        if (claimed == 0) return false;
        var notification = await _db.OrderNotifications.Include(n => n.Order).FirstAsync(n => n.Id == id);
        try
        {
            // For status notifications, use the email service to send formatted HTML emails
            if (notification.Kind == "StatusNotification")
            {
                await _emailService.SendOrderStatusNotificationAsync(notification.Order);
            }
            else
            {
                // Legacy text-based notifications
                var message = new MimeMessage();
                message.From.Add(MailboxAddress.Parse(_configuration["EmailSettings:SenderEmail"] ?? ""));
                message.To.Add(MailboxAddress.Parse(notification.Order.CustomerEmail ?? ""));
                message.Subject = notification.Kind switch
                {
                    "Confirmation" => $"Order #{notification.OrderId} confirmed",
                    "Production" => $"Order #{notification.OrderId} in production",
                    "Cancellation" => $"Order #{notification.OrderId} cancelled and refunded",
                    _ => $"Order #{notification.OrderId} shipped"
                };
                message.Body = new TextPart("plain")
                {
                    Text = notification.Kind switch
                    {
                        "Confirmation" => $"Thank you. Your order #{notification.OrderId} has been paid and is being prepared.",
                        "Production" => $"Your order #{notification.OrderId} is now in production.",
                        "Cancellation" => $"Your order #{notification.OrderId} has been cancelled and a full refund issued to your original payment method.",
                        _ => ShipmentText(notification.Order)
                    }
                };
                using var client = new SmtpClient();
                client.Timeout = 30000;
                await client.ConnectAsync(_configuration["EmailSettings:Host"] ?? "", int.Parse(_configuration["EmailSettings:Port"] ?? "587"), SecureSocketOptions.StartTls);
                await client.AuthenticateAsync(_configuration["EmailSettings:Username"] ?? "", _configuration["EmailSettings:Password"] ?? "");
                await client.SendAsync(message);
            }

            notification.SentAtUtc = DateTime.UtcNow;
            notification.LastError = null;
            notification.NextAttemptAtUtc = null;
        }
        catch (Exception)
        {
            // Avoid storing SMTP responses, which can contain customer data or credentials.
            notification.LastError = "Delivery failed; check email configuration and retry.";
            notification.NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(notification.Attempts, 6))));
        }
        notification.SendingUntilUtc = null;
        await _db.SaveChangesAsync();
        return notification.SentAtUtc != null;
    }

    private string ShipmentText(Models.Order o)
    {
        var text = $"Your order #{o.Id} has shipped via {o.ShippingCarrier ?? "carrier"}. Tracking: {o.TrackingNumber}";
        var url = Models.Carriers.TrackingUrl(o.ShippingCarrier, o.TrackingNumber);
        if (url != null) text += $"\nTrack it: {url}";
        var site = _configuration["SiteUrl"]?.TrimEnd('/');
        if (!string.IsNullOrEmpty(site)) text += $"\nOrder status: {site}/Track";
        return text;
    }
}

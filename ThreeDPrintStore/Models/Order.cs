using System.ComponentModel.DataAnnotations;

namespace ThreeDPrintStore.Models;

public enum OrderStatus
{
    PendingPayment,
    Paid,
    Processing,
    Shipped,
    Completed,
    Cancelled,
    Refunded
}

public class Order
{
    public int Id { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public OrderStatus Status { get; set; }
    public long SubtotalCents { get; set; }
    public long ShippingCents { get; set; }
    public long TotalCents { get; set; }
    [MaxLength(3)] public string Currency { get; set; } = "usd";
    [MaxLength(255)] public string? StripeSessionId { get; set; }
    [MaxLength(64)] public string CheckoutToken { get; set; } = "";
    [MaxLength(64)] public string? ActiveCartKey { get; set; }
    [MaxLength(64)] public string? CartKey { get; set; }
    [MaxLength(500)] public string? CheckoutOrigin { get; set; }
    [MaxLength(500)] public string? NextCartIdentity { get; set; }
    [MaxLength(255)] public string? StripePaymentIntentId { get; set; }
    [MaxLength(255)] public string? CustomerEmail { get; set; }
    [MaxLength(255)] public string? ShippingName { get; set; }
    [MaxLength(1000)] public string? ShippingAddress { get; set; }
    public bool PremiumCacheDrop { get; set; }
    [MaxLength(100)] public string? SponsorName { get; set; }
    [MaxLength(100)] public string? SocialHandle { get; set; }
    [MaxLength(500)] public string? SponsorMessage { get; set; }
    [MaxLength(255)] public string? TrackingNumber { get; set; }
    [MaxLength(20)] public string? ShippingCarrier { get; set; }
    public int? PrintRequestId { get; set; }
    public DateTime? ShippedAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public DateTime? RefundedAtUtc { get; set; }
    [MaxLength(255)] public string? StripeRefundId { get; set; }
    public List<OrderItem> Items { get; set; } = new();
    public List<OrderNotification> Notifications { get; set; } = new();
    public List<CheckoutSubmission> CheckoutSubmissions { get; set; } = new();
}

public class CheckoutSubmission
{
    [MaxLength(64)] public string Token { get; set; } = "";
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    [MaxLength(255)] public string Name { get; set; } = "";
    public long UnitPriceCents { get; set; }
    public int Quantity { get; set; }
}

public class OrderNotification
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    [MaxLength(30)] public string Kind { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SentAtUtc { get; set; }
    public DateTime? SendingUntilUtc { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }
    public int Attempts { get; set; }
    [MaxLength(500)] public string? LastError { get; set; }
}

public static class Carriers
{
    public static readonly string[] All = { "USPS", "UPS" };

    public static string? TrackingUrl(string? carrier, string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return null;
        var n = Uri.EscapeDataString(number);
        return carrier?.Trim().ToUpperInvariant() switch
        {
            "USPS" => $"https://tools.usps.com/go/TrackConfirmAction?tLabels={n}",
            "UPS" => $"https://www.ups.com/track?tracknum={n}",
            "FEDEX" => $"https://www.fedex.com/fedextrack/?trknbr={n}",
            _ => null
        };
    }
}

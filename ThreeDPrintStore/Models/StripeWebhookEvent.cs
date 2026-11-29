using System.ComponentModel.DataAnnotations;

namespace ThreeDPrintStore.Models;

/// <summary>
/// Logs all Stripe webhook events received for idempotency and debugging.
/// Prevents duplicate processing of the same webhook event.
/// </summary>
public class StripeWebhookEvent
{
    public int Id { get; set; }
    
    /// <summary>Stripe event ID - unique identifier for each webhook event from Stripe</summary>
    [MaxLength(255)]
    public string StripeEventId { get; set; } = "";
    
    /// <summary>Type of webhook event (e.g., "checkout.session.completed")</summary>
    [MaxLength(100)]
    public string EventType { get; set; } = "";
    
    /// <summary>Payment Intent ID from Stripe if applicable</summary>
    [MaxLength(255)]
    public string? PaymentIntentId { get; set; }
    
    /// <summary>Session ID from Stripe if applicable</summary>
    [MaxLength(255)]
    public string? SessionId { get; set; }
    
    /// <summary>Associated order ID if this webhook relates to an order</summary>
    public int? OrderId { get; set; }
    
    /// <summary>Associated print request ID if this webhook relates to a quote</summary>
    public int? PrintRequestId { get; set; }
    
    /// <summary>Processing status: Pending, Processed, Failed</summary>
    [MaxLength(20)]
    public string Status { get; set; } = "Pending";
    
    /// <summary>Full webhook event JSON payload for debugging</summary>
    public string? Payload { get; set; }
    
    /// <summary>Error message if processing failed</summary>
    public string? ErrorMessage { get; set; }
    
    /// <summary>Number of processing attempts</summary>
    public int ProcessingAttempts { get; set; } = 0;
    
    /// <summary>When this webhook was received</summary>
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    
    /// <summary>When this webhook was processed</summary>
    public DateTime? ProcessedAtUtc { get; set; }
}

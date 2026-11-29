using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Stripe.Checkout;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;

namespace ThreeDPrintStore.Controllers;

[Route("api/webhook")]
[ApiController]
public class StripeWebhookController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly ILogger<StripeWebhookController> _logger;
    private readonly StripeWebhookService _webhookService;

    public StripeWebhookController(
        ApplicationDbContext db,
        IConfiguration configuration,
        ILogger<StripeWebhookController> logger,
        StripeWebhookService webhookService)
        => (_db, _configuration, _logger, _webhookService) = (db, configuration, logger, webhookService);

    [HttpPost("stripe")]
    public async Task<IActionResult> HandleStripeWebhook()
    {
        var secret = _configuration["Stripe:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            _logger.LogError("Stripe webhook secret not configured.");
            return StatusCode(503, "Service unavailable: webhook not configured");
        }

        Event stripeEvent;
        try
        {
            var json = await new StreamReader(Request.Body).ReadToEndAsync();
            // The account's webhook API version can be newer than the Stripe.net SDK's expected version.
            // The signature is still verified; we only read stable fields, so skip the version check.
            stripeEvent = EventUtility.ConstructEvent(json, Request.Headers["Stripe-Signature"], secret,
                tolerance: 300, throwOnApiVersionMismatch: false);
        }
        catch (StripeException ex)
        {
            _logger.LogWarning(ex, "Invalid Stripe webhook signature.");
            return BadRequest("Invalid signature");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to parse Stripe webhook.");
            return BadRequest("Failed to parse webhook");
        }

        try
        {
            _logger.LogInformation("Received Stripe webhook event: {EventType} (ID: {EventId})", 
                stripeEvent.Type, stripeEvent.Id);

            // Process webhook through service (handles idempotency and logging)
            await _webhookService.ProcessWebhookEventAsync(stripeEvent);

            // Always return 200 OK to Stripe so it doesn't retry
            // The service handles all the business logic and error logging
            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stripe webhook processing failed; Stripe should retry (Event ID: {EventId}).", stripeEvent?.Id);
            // Return 500 so Stripe retries
            return StatusCode(500, "Internal server error");
        }
    }
}

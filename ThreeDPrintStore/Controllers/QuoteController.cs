using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;


public class QuoteController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IEmailService _emailService;
    private readonly IWebHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly ILogger<QuoteController> _logger;

    public QuoteController(ApplicationDbContext db, IEmailService emailService, IWebHostEnvironment environment,
        IConfiguration configuration, ILogger<QuoteController> logger)
    {
        _db = db;
        _emailService = emailService;
        _environment = environment;
        _configuration = configuration;
        _logger = logger;
    }

    [Authorize(Policy = "Admin")]
    public async Task<IActionResult> AdminRequests() =>
        View(await _db.PrintRequests.Include(r => r.Quote).AsNoTracking().OrderByDescending(r => r.SubmittedAt).ToListAsync());

    [HttpGet]
    public IActionResult RequestForm() => View(new PrintRequestInput());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(PrivateUploadStore.RequestLimit)]
    public async Task<IActionResult> RequestForm(PrintRequestInput input, CancellationToken cancellationToken)
    {
        bool hasModelFile = input.ModelFile != null && input.ModelFile.Length > 0;

        if (hasModelFile && !input.FilePermissionConfirmed)
        {
            ModelState.AddModelError(
                nameof(input.FilePermissionConfirmed),
                "You must read the Terms and confirm and agree before I print your 3d model."
            );
        }
        if (!ModelState.IsValid) return View(input);
        PrintRequest request;
        try
        {
            request = await new PrintRequestSubmission(_db, _environment, _configuration).SaveAsync(input, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return View(input);
        }
        try { await _emailService.SendSubmissionConfirmationAsync(request); }
        catch (Exception ex) { _logger.LogError(ex, "Submission confirmation failed for request {RequestId}", request.Id); }
        try { await _emailService.SendSubmissionNotificationAsync(request); }
        catch (Exception ex) { _logger.LogError(ex, "Shop notification failed for request {RequestId}; review it in the admin requests page", request.Id); }
        return RedirectToAction(nameof(ThankYou));
    }

    [HttpGet]
    public IActionResult ThankYou() => View();

    [Authorize(Policy = "Admin")]
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var request = await _db.PrintRequests.Include(r => r.Quote).FirstOrDefaultAsync(r => r.Id == id);
        return request == null ? NotFound() : View(request);
    }

    [Authorize(Policy = "Admin")]
    [HttpGet]
    public async Task<IActionResult> Download(int id, bool reference = false)
    {
        var request = await _db.PrintRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id);
        if (request == null) return NotFound();
        var path = new PrivateUploadStore(_environment, _configuration).Find(reference ? request.ReferenceImagePath : request.FilePath, reference);
        if (path == null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return PhysicalFile(path, "application/octet-stream", Path.GetFileName(path));
    }

    [Authorize(Policy = "Admin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateQuote(QuoteCalculationInput input)
    {
        if (!ModelState.IsValid || input.PrintRequestId <= 0 || input.ColorCount is < 1 or > 4
            || input.FilamentGrams is <= 0 or > 100000 || input.EstimatedPrintHours is <= 0 or > 10000
            || input.MaterialCostPerGram is < 0 or > 10000 || input.HourlyMachineRate is < 0 or > 10000
            || input.MultiColorFeePerColor is < 0 or > 10000 || input.BaseHandlingFee is < 0 or > 10000)
            return BadRequest("Invalid quote inputs.");
        var request = await _db.PrintRequests.Include(r => r.Quote).FirstOrDefaultAsync(r => r.Id == input.PrintRequestId);
        if (request == null) return NotFound();
        if (request.Status != QuoteStatus.PendingReview || request.Quote != null || input.ColorCount != request.RequestedColorsCount)
            return Conflict("This request cannot be quoted.");

        var material = input.FilamentGrams * input.MaterialCostPerGram;
        var labor = input.EstimatedPrintHours * input.HourlyMachineRate;
        var colors = (input.ColorCount - 1) * input.MultiColorFeePerColor;
        var total = Math.Round(material + labor + colors + input.BaseHandlingFee, 2, MidpointRounding.AwayFromZero);
        if (total < 0.50m || total + (request.PremiumCacheDrop ? QuotePricing.PremiumCacheDropPrice : 0m) > 999999.99m)
            return BadRequest("Quote total is outside the supported range.");
        _db.PrintQuotes.Add(new PrintQuote
        {
            PrintRequestId = request.Id, FilamentGrams = input.FilamentGrams, EstimatedPrintHours = input.EstimatedPrintHours,
            ColorCount = input.ColorCount, MaterialCostPerGram = input.MaterialCostPerGram, MaterialSubtotal = material,
            LaborMachineSubtotal = labor, MultiColorSurcharge = colors, BaseHandlingFee = input.BaseHandlingFee,
            FinalTotalPrice = total, CalculatedAt = DateTime.UtcNow
        });
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            if (await _db.PrintQuotes.AsNoTracking().AnyAsync(q => q.PrintRequestId == request.Id))
                return Conflict("A quote already exists.");
            throw;
        }
        return RedirectToAction(nameof(Details), new { id = request.Id });
    }

    [Authorize(Policy = "Admin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendEmailQuote(int requestId)
    {
        var origin = PublicOrigin.Get(_configuration, _environment);
        if (origin == null) return StatusCode(503, "Quote payment is unavailable: public origin is not configured.");
        var request = await _db.PrintRequests.Include(r => r.Quote).FirstOrDefaultAsync(r => r.Id == requestId);
        if (request?.Quote == null) return NotFound();
        if (request.Status is not (QuoteStatus.PendingReview or QuoteStatus.QuoteSent))
            return Conflict("This quote can no longer be sent.");

        var order = await _db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.PrintRequestId == requestId);
        if (order == null)
        {
            var cents = (long)Math.Round(request.Quote.FinalTotalPrice * 100m, MidpointRounding.AwayFromZero);
            var subtotal = cents + (request.PremiumCacheDrop ? QuotePricing.PremiumCacheDropCents : 0);
            var shipping = subtotal >= 5000 ? 0 : 699;
            order = new Order
            {
                PrintRequestId = requestId, Status = OrderStatus.PendingPayment, CheckoutOrigin = origin,
                CheckoutToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
                SubtotalCents = subtotal, ShippingCents = shipping, TotalCents = subtotal + shipping, CustomerEmail = request.CustomerEmail,
                PremiumCacheDrop = request.PremiumCacheDrop, SponsorName = request.SponsorName,
                SocialHandle = request.SocialHandle, SponsorMessage = request.SponsorMessage,
                Items = { new OrderItem { ProductId = 0, Name = $"Custom 3D print (request #{request.Id})", UnitPriceCents = cents, Quantity = 1 } }
            };
            if (request.PremiumCacheDrop)
                order.Items.Add(new OrderItem { Name = "Premium Cache Drop", UnitPriceCents = QuotePricing.PremiumCacheDropCents, Quantity = 1 });
            _db.Orders.Add(order);
            try { await _db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                _db.ChangeTracker.Clear();
                order = await _db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.PrintRequestId == requestId);
                if (order == null) throw;
                request = await _db.PrintRequests.Include(r => r.Quote).FirstAsync(r => r.Id == requestId);
            }
        }
        if (order.Status != OrderStatus.PendingPayment) return Conflict("This quote has already been paid.");
        if (request.PremiumCacheDrop && !order.PremiumCacheDrop)
            return Conflict("This older premium quote needs manual reconciliation before payment.");

        try
        {
            await _emailService.SendEmailAsync(request, request.Quote!, $"{origin}/Quote/PayQuote?token={order.CheckoutToken}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Quote email failed for request {RequestId}", requestId);
            if (_environment.IsDevelopment())
                return StatusCode(502, QuoteEmailFailureDetails(ex));
            return StatusCode(502, "The quote email could not be sent. Check email settings and try again.");
        }
        await _db.PrintRequests.Where(r => r.Id == requestId && r.Status == QuoteStatus.PendingReview)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, QuoteStatus.QuoteSent));
        return RedirectToAction(nameof(Details), new { id = requestId });
    }

    private string QuoteEmailFailureDetails(Exception exception)
    {
        var settings = new[] { "Host", "Port", "Username", "Password", "SenderEmail" };
        var details = settings.Select(name =>
        {
            var key = $"EmailSettings:{name}";
            var value = _configuration[key];
            var source = ConfigurationSource(key);
            var displayValue = name is "Host" or "Port"
                ? string.IsNullOrWhiteSpace(value) ? "(not populated)" : value
                : string.IsNullOrWhiteSpace(value) ? "not populated" : "populated";
            return $"{name}: {displayValue} (source: {source})";
        });

        return "Quote email failed during development.\n" +
               $"Reason: {exception.Message}\n\n" +
               $"Exact exception:\n{exception}\n\n" +
               "Effective SMTP settings (secret values are not displayed):\n" +
               string.Join("\n", details);
    }

    private string ConfigurationSource(string key)
    {
        if (_configuration is not IConfigurationRoot root) return "unknown";

        foreach (var provider in root.Providers.Reverse())
        {
            if (!provider.TryGet(key, out _)) continue;

            if (provider is EnvironmentVariablesConfigurationProvider)
                return "environment variables";
            if (provider is JsonConfigurationProvider json)
            {
                var path = json.Source.Path ?? "";
                if (path.EndsWith("secrets.json", StringComparison.OrdinalIgnoreCase))
                    return "user secrets";
                if (Path.GetFileName(path).StartsWith("appsettings", StringComparison.OrdinalIgnoreCase))
                    return Path.GetFileName(path);
            }

            return provider.GetType().Name;
        }

        return "not configured";
    }

    [HttpGet]
    public async Task<IActionResult> PayQuote(string? token)
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        if (string.IsNullOrEmpty(token) || token.Length != 64) return NotFound();
        var order = await _db.Orders.Include(o => o.Items).Include(o => o.PrintRequest).ThenInclude(pr => pr.Quote).AsNoTracking().FirstOrDefaultAsync(o => o.CheckoutToken == token && o.PrintRequestId != null);
        if (order == null) return NotFound();
        if (order.Status != OrderStatus.PendingPayment) return RedirectToAction(nameof(QuoteAlreadyPaid));
        if (order.PrintRequest?.PremiumCacheDrop == true && !order.PremiumCacheDrop)
            return Conflict("This older premium quote needs manual reconciliation. Please contact the store.");
        var origin = PublicOrigin.Get(_configuration, _environment);
        if (origin == null) return StatusCode(503, "Payment is unavailable: public origin is not configured.");
        try
        {
            string? previous = null;
            if (order.StripeSessionId != null)
            {
                var existing = await new Stripe.Checkout.SessionService().GetAsync(order.StripeSessionId);
                if (existing.PaymentStatus == "paid") return RedirectToAction(nameof(QuoteAlreadyPaid));
                if (existing.Status == "open" && !string.IsNullOrEmpty(existing.Url)) return Redirect(existing.Url);
                previous = existing.Id;
            }

            var lineItems = order.Items.Select(i => new Stripe.Checkout.SessionLineItemOptions
            {
                Quantity = i.Quantity,
                PriceData = new Stripe.Checkout.SessionLineItemPriceDataOptions
                {
                    Currency = "usd", UnitAmount = i.UnitPriceCents,
                    ProductData = new Stripe.Checkout.SessionLineItemPriceDataProductDataOptions { Name = i.Name }
                }
            }).ToList();

            var options = new Stripe.Checkout.SessionCreateOptions
            {
                Mode = "payment",
                LineItems = lineItems,
                Metadata = new Dictionary<string, string> 
                { 
                    ["order_id"] = order.Id.ToString(), 
                    ["order_token"] = order.CheckoutToken, 
                    ["request_id"] = order.PrintRequestId?.ToString() ?? "", 
                    ["quote_id"] = order.PrintRequest?.Quote?.Id.ToString() ?? "" 
                },

                
           
                CustomerEmail = order.CustomerEmail,
                ShippingAddressCollection = new Stripe.Checkout.SessionShippingAddressCollectionOptions { AllowedCountries = new List<string> { "US" } },
                ShippingOptions = new List<Stripe.Checkout.SessionShippingOptionOptions> {
                    new() { ShippingRateData = new Stripe.Checkout.SessionShippingOptionShippingRateDataOptions {
                        Type = "fixed_amount", DisplayName = order.ShippingCents == 0 ? "Free US shipping" : "USPS Shipping",
                        FixedAmount = new Stripe.Checkout.SessionShippingOptionShippingRateDataFixedAmountOptions { Amount = order.ShippingCents, Currency = "usd" } } }
                },
                SuccessUrl = origin + "/Quote/PaymentSuccess",
                CancelUrl = origin + "/Quote/PaymentCancelled"
            };
            // A deterministic key makes concurrent clicks share one session, so the webhook's session match holds.
            var session = await new Stripe.Checkout.SessionService().CreateAsync(options,
                new Stripe.RequestOptions { IdempotencyKey = $"quote-order-{order.Id}-after-{previous ?? "none"}" });
            if (string.IsNullOrEmpty(session.Id) || string.IsNullOrEmpty(session.Url)) return PaymentUnavailable();
            await _db.Orders.Where(o => o.Id == order.Id && o.Status == OrderStatus.PendingPayment && o.StripeSessionId == previous)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.StripeSessionId, session.Id));
            var stored = await _db.Orders.AsNoTracking().Where(o => o.Id == order.Id).Select(o => o.StripeSessionId).SingleAsync();
            return stored == session.Id ? Redirect(session.Url) : RedirectToAction(nameof(PayQuote), new { token });
        }
        catch (Stripe.StripeException ex)
        {
            _logger.LogError(ex, "Unable to create quote checkout for order {OrderId}", order.Id);
            return PaymentUnavailable();
        }
    }

    private IActionResult PaymentUnavailable()
    {
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status503ServiceUnavailable, "Payment is temporarily unavailable. Please try again shortly or contact the store.");
    }


    [HttpGet] public IActionResult PaymentSuccess() => View();
    [HttpGet] public IActionResult PaymentCancelled() => View();
    [HttpGet] public IActionResult QuoteAlreadyPaid() => View();
}

using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Stripe.Checkout;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;

namespace ThreeDPrintStore.Controllers;

public class CartController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<CartController> _logger;

    public CartController(ApplicationDbContext db, ILogger<CartController> logger)
    {
        _db = db;
        _logger = logger;
    }

    private List<CartItem> ReadCart()
    {
        try
        {
            var stored = JsonSerializer.Deserialize<List<CartItem>>(HttpContext.Session.GetString("Cart") ?? "[]") ?? new();
            var result = new List<CartItem>();

            foreach (var item in stored)
            {
                var product = ProductCatalog.Find(item.ProductId);
                if (product == null || item.Quantity < 1 || item.Quantity > product.MaxQuantity || result.Any(i => i.ProductId == item.ProductId))
                    continue;

                result.Add(new CartItem
                {
                    ProductId = product.Id,
                    Name = product.Name,
                    Price = product.PriceCents / 100m,
                    Quantity = item.Quantity
                });
            }
            return result;
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private void SaveCart(List<CartItem> cart) =>
        HttpContext.Session.SetString("Cart", JsonSerializer.Serialize(cart));

    [HttpGet]
    public IActionResult Index()
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        return View(ReadCart());
        */
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult AddAjax(int productId)
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        var product = ProductCatalog.Find(productId);
        if (product == null) return BadRequest("Unknown product.");

        var cart = ReadCart();
        var item = cart.FirstOrDefault(i => i.ProductId == productId);

        if (item?.Quantity >= product.MaxQuantity)
            return BadRequest("Product quantity limit reached.");

        if (item == null)
            cart.Add(new CartItem { ProductId = product.Id, Name = product.Name, Price = product.PriceCents / 100m, Quantity = 1 });
        else
            item.Quantity++;

        SaveCart(cart);
        return Json(new { success = true, cartCount = cart.Sum(i => i.Quantity) });
        */
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Update(int productId, int quantity)
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        var product = ProductCatalog.Find(productId);
        if (product == null || quantity < 0 || quantity > product.MaxQuantity)
            return BadRequest("Invalid quantity.");

        var cart = ReadCart();
        var item = cart.FirstOrDefault(i => i.ProductId == productId);
        if (item == null) return BadRequest("Item not in cart.");

        if (quantity == 0)
            cart.Remove(item);
        else
            item.Quantity = quantity;

        SaveCart(cart);
        return RedirectToAction(nameof(Index));
        */
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Checkout(bool includeCacheDrop, string? sponsorName, string? socialHandle, string? sponsorMessage)
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        if (includeCacheDrop && ((sponsorName?.Length ?? 0) > 100 || (socialHandle?.Length ?? 0) > 100 || (sponsorMessage?.Length ?? 0) > 500))
            return BadRequest("Premium Cache Drop details are too long.");

        var cart = ReadCart();
        if (cart.Count == 0) return RedirectToAction(nameof(Index));

        var domain = $"{Request.Scheme}://{Request.Host}";
        var subtotal = cart.Sum(i => ProductCatalog.Find(i.ProductId)!.PriceCents * i.Quantity) + (includeCacheDrop ? 500 : 0);
        var shipping = subtotal >= 5000 ? 0 : 699;

        var order = new Order
        {
            CheckoutToken = Guid.NewGuid().ToString(),
            CheckoutOrigin = domain,
            SubtotalCents = subtotal,
            ShippingCents = shipping,
            TotalCents = subtotal + shipping,
            PremiumCacheDrop = includeCacheDrop,
            SponsorName = includeCacheDrop ? sponsorName?.Trim() : null,
            SocialHandle = includeCacheDrop ? socialHandle?.Trim() : null,
            SponsorMessage = includeCacheDrop ? sponsorMessage?.Trim() : null,
            Items = cart.Select(i => new OrderItem
            {
                ProductId = i.ProductId,
                Name = i.Name,
                UnitPriceCents = ProductCatalog.Find(i.ProductId)!.PriceCents,
                Quantity = i.Quantity
            }).ToList()
        };

        try
        {
            _db.Orders.Add(order);
            await _db.SaveChangesAsync();

            var lines = order.Items.Select(i => CreateLineItem(i.Name, i.UnitPriceCents, i.Quantity)).ToList();
            if (order.PremiumCacheDrop)
                lines.Add(CreateLineItem("Premium Cache Drop", 1000, 1));

            var options = new SessionCreateOptions
            {
                Mode = "payment",
                LineItems = lines,
                Metadata = new Dictionary<string, string>
                {
                    ["order_id"] = order.Id.ToString(),
                    ["order_token"] = order.CheckoutToken
                },
                ShippingAddressCollection = new SessionShippingAddressCollectionOptions
                {
                    AllowedCountries = new List<string> { "US" }
                },
                ShippingOptions = new List<SessionShippingOptionOptions>
                {
                    new()
                    {
                        ShippingRateData = new SessionShippingOptionShippingRateDataOptions
                        {
                            Type = "fixed_amount",
                            DisplayName = order.ShippingCents == 0 ? "Free US shipping" : "USPS Shipping",
                            FixedAmount = new SessionShippingOptionShippingRateDataFixedAmountOptions
                            {
                                Amount = order.ShippingCents,
                                Currency = "usd"
                            }
                        }
                    }
                },
                SuccessUrl = $"{domain}/Cart/Success?session_id={{CHECKOUT_SESSION_ID}}",
                CancelUrl = $"{domain}/Cart/Cancel"
            };

            var session = await CreateSessionAsync(options, order.CheckoutToken);
            if (string.IsNullOrEmpty(session.Id) || string.IsNullOrEmpty(session.Url))
                return StatusCode(503, "Checkout is temporarily unavailable. Please try again.");

            order.StripeSessionId = session.Id;
            await _db.SaveChangesAsync();

            return Redirect(session.Url);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unable to start Stripe checkout.");
            return StatusCode(503, "Checkout is temporarily unavailable. Please try again.");
        }
        */
    }

    [HttpGet]
    public IActionResult Cancel()
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        return RedirectToAction(nameof(Index));
        */
    }

    [HttpGet]
    public async Task<IActionResult> Success(string? session_id)
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        var model = new CheckoutConfirmationViewModel();
        if (string.IsNullOrWhiteSpace(session_id)) return View(model);

        try
        {
            var session = await GetSessionAsync(session_id);
            if (session.Status != "complete" ||
                session.PaymentStatus != "paid" ||
                session.Mode != "payment" ||
                session.Currency != "usd" ||
                session.Metadata == null ||
                !session.Metadata.TryGetValue("order_id", out var orderIdValue) ||
                !int.TryParse(orderIdValue, NumberStyles.None, CultureInfo.InvariantCulture, out var orderId) ||
                !session.Metadata.TryGetValue("order_token", out var token))
            {
                return View(model);
            }

            var order = await _db.Orders.AsNoTracking().Include(o => o.Items)
                .SingleOrDefaultAsync(o => o.Id == orderId && o.CheckoutToken == token);

            if (order == null || order.TotalCents != session.AmountTotal || order.StripeSessionId != session.Id)
                return View(model);

            model.Order = order;
            model.PaymentConfirmed = true;
            HttpContext.Session.Remove("Cart");
        }
        catch (Stripe.StripeException ex)
        {
            _logger.LogWarning(ex, "Unable to verify checkout return session.");
        }

        return View(model);
        */
    }

    private static SessionLineItemOptions CreateLineItem(string name, long cents, int quantity) => new()
    {
        Quantity = quantity,
        PriceData = new SessionLineItemPriceDataOptions
        {
            Currency = "usd",
            UnitAmount = cents,
            ProductData = new SessionLineItemPriceDataProductDataOptions { Name = name }
        }
    };

    protected virtual Task<Session> CreateSessionAsync(SessionCreateOptions options, string idempotencyKey) =>
        new SessionService().CreateAsync(options, new Stripe.RequestOptions { IdempotencyKey = idempotencyKey });

    protected virtual Task<Session> GetSessionAsync(string sessionId) =>
        new SessionService().GetAsync(sessionId);
}

public class CheckoutConfirmationViewModel
{
    public Order? Order { get; set; }
    public bool PaymentConfirmed { get; set; }
}
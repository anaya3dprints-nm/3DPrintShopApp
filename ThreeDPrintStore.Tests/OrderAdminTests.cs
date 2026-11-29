using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using Xunit;

namespace ThreeDPrintStore.Tests;

public class OrderAdminTests
{
    [Fact]
    public async Task AdminOrderPagesRenderShippedOrderAndTrackingProgress()
    {
        using var factory = new StoreFactory();
        factory.InitializeDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Orders.Add(new Order
            {
                Id = 42,
                Status = OrderStatus.Shipped,
                TotalCents = 1395,
                SubtotalCents = 1395,
                CustomerEmail = "buyer@example.com",
                ShippingName = "Pat Buyer",
                ShippingAddress = "{\"line1\":\"1 Main St\",\"city\":\"Austin\"}",
                ShippingCarrier = "USPS",
                TrackingNumber = "9400TESTTRACK",
                ShippedAtUtc = DateTime.UtcNow,
                CheckoutToken = "tok42",
                Items = { new OrderItem { ProductId = 1, Name = "Widget", UnitPriceCents = 1395, Quantity = 1 } }
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateStoreClient();
        var token = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        var login = await client.PostAsync("/Account/Login", HttpTestHelpers.Form(token,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var list = await (await client.GetAsync("/Order/Index")).Content.ReadAsStringAsync();
        Assert.Contains("$13.95", list);
        Assert.DoesNotContain("ToString", list);

        var details = await client.GetAsync("/Order/Details/42");
        var detailsHtml = await details.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        Assert.Contains("9400TESTTRACK", detailsHtml);
        Assert.Contains("Shipped Date", detailsHtml);
        Assert.Contains("buyer@example.com", detailsHtml);

        var trackToken = await HttpTestHelpers.AntiforgeryToken(client, "/Track/Index");
        var track = await client.PostAsync("/Track/Index", HttpTestHelpers.Form(trackToken,
            ("orderId", "42"), ("email", "buyer@example.com")));
        var trackHtml = await track.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, track.StatusCode);
        Assert.Contains("9400TESTTRACK", trackHtml);
        Assert.Contains("progress-bar", trackHtml);
    }

    [Fact]
    public async Task AdminMarkingPendingOrderPaidDeductsInventoryOnce()
    {
        using var factory = new StoreFactory();
        factory.InitializeDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.ProductInventories.Add(new ProductInventory { ProductId = 7, QuantityAvailable = 10, QuantitySold = 0 });
            db.Orders.Add(new Order
            {
                Id = 43,
                Status = OrderStatus.PendingPayment,
                TotalCents = 2790,
                SubtotalCents = 2790,
                CheckoutToken = "tok43",
                Items = { new OrderItem { ProductId = 7, Name = "Gadget", UnitPriceCents = 1395, Quantity = 2 } }
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateStoreClient();
        var token = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        await client.PostAsync("/Account/Login", HttpTestHelpers.Form(token,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));

        var formToken = await HttpTestHelpers.AntiforgeryToken(client, "/Order/Details/43");
        var first = await client.PostAsync("/Order/UpdateStatus", HttpTestHelpers.Form(formToken,
            ("id", "43"), ("newStatus", "Paid")));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

        // A repeat Paid request is an invalid transition and must not deduct stock again.
        var second = await client.PostAsync("/Order/UpdateStatus", HttpTestHelpers.Form(formToken,
            ("id", "43"), ("newStatus", "Paid")));
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var inventory = await verifyDb.ProductInventories.AsNoTracking().SingleAsync(p => p.ProductId == 7);
        Assert.Equal(8, inventory.QuantityAvailable);
        Assert.Equal(2, inventory.QuantitySold);
        Assert.Equal(OrderStatus.Paid, (await verifyDb.Orders.AsNoTracking().SingleAsync(o => o.Id == 43)).Status);
    }
}

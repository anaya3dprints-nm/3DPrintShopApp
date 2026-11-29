using System.Net;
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
}

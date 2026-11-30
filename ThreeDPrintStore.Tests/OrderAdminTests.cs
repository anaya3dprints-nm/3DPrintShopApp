using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;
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

        // A repeat Paid request is a no-op and must not deduct stock or send another email.
        var second = await client.PostAsync("/Order/UpdateStatus", HttpTestHelpers.Form(formToken,
            ("id", "43"), ("newStatus", "Paid")));
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var inventory = await verifyDb.ProductInventories.AsNoTracking().SingleAsync(p => p.ProductId == 7);
        Assert.Equal(8, inventory.QuantityAvailable);
        Assert.Equal(2, inventory.QuantitySold);
        Assert.Equal(OrderStatus.Paid, (await verifyDb.Orders.AsNoTracking().SingleAsync(o => o.Id == 43)).Status);
    }

    [Fact]
    public async Task AdminCanManuallyShipOrderAndCustomerCanViewTrackingDetails()
    {
        using var factory = new StoreFactory();
        factory.InitializeDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Orders.Add(new Order
            {
                Id = 44,
                Status = OrderStatus.Processing,
                TotalCents = 1395,
                SubtotalCents = 1395,
                CustomerEmail = "buyer@example.com",
                CheckoutToken = "tok44",
                Notifications = { new OrderNotification { Kind = "StatusNotification" } }
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateStoreClient();
        var loginToken = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        await client.PostAsync("/Account/Login", HttpTestHelpers.Form(loginToken,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));
        var formToken = await HttpTestHelpers.AntiforgeryToken(client, "/Order/Details/44");

        var response = await client.PostAsync("/Order/UpdateStatus", HttpTestHelpers.Form(formToken,
            ("id", "44"), ("newStatus", "Shipped"),
            ("carrier", "Local Courier"), ("trackingNumber", "MANUAL-123")));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        DateTime shippedAt;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var order = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == 44);
            Assert.Equal(OrderStatus.Shipped, order.Status);
            Assert.Equal("Local Courier", order.ShippingCarrier);
            Assert.Equal("MANUAL-123", order.TrackingNumber);
            Assert.NotNull(order.ShippedAtUtc);
            shippedAt = order.ShippedAtUtc.Value;
            Assert.Equal(2, await db.OrderNotifications.CountAsync(n => n.OrderId == 44));
        }

        response = await client.PostAsync("/Order/UpdateStatus", HttpTestHelpers.Form(formToken,
            ("id", "44"), ("newStatus", "Shipped"),
            ("carrier", "Updated Courier"), ("trackingNumber", "MANUAL-456")));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var order = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == 44);
            Assert.Equal(shippedAt, order.ShippedAtUtc);
            Assert.Equal("Updated Courier", order.ShippingCarrier);
            Assert.Equal("MANUAL-456", order.TrackingNumber);
            Assert.Equal(2, await db.OrderNotifications.CountAsync(n => n.OrderId == 44));
        }

        var trackToken = await HttpTestHelpers.AntiforgeryToken(client, "/Track/Index");
        var trackingPage = await client.PostAsync("/Track/Index", HttpTestHelpers.Form(trackToken,
            ("orderId", "44"), ("email", "buyer@example.com")));
        var html = await trackingPage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, trackingPage.StatusCode);
        Assert.Contains("Order #44", html);
        Assert.Contains("Shipped", html);
        Assert.Contains("Updated Courier", html);
        Assert.Contains("MANUAL-456", html);
    }

    [Fact]
    public async Task OrderDashboardShowsMetricsAndFiltersOrders()
    {
        using var factory = new StoreFactory();
        factory.InitializeDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Orders.AddRange(
                new Order { Id = 51, Status = OrderStatus.Paid, TotalCents = 2500, CustomerEmail = "buyer@example.com", CheckoutToken = "tok51" },
                new Order { Id = 52, Status = OrderStatus.Processing, TotalCents = 3000, CustomerEmail = "other@example.com", CheckoutToken = "tok52" },
                new Order { Id = 53, Status = OrderStatus.Shipped, TotalCents = 4000, CustomerEmail = "buyer@example.com", CheckoutToken = "tok53" },
                new Order { Id = 54, Status = OrderStatus.PendingPayment, TotalCents = 5000, CustomerEmail = "buyer@example.com", CheckoutToken = "tok54" });
            await db.SaveChangesAsync();
        }
        using var client = factory.CreateStoreClient();
        var token = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        await client.PostAsync("/Account/Login", HttpTestHelpers.Form(token,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));

        var response = await client.GetAsync("/Order/Index?customerEmail=buyer%40example.com&status=Shipped&sort=oldest");

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Total Orders", html);
        Assert.Contains("$95.00", html);
        Assert.Contains("Pending", html);
        Assert.Contains("Processing", html);
        Assert.Contains("Shipped", html);
        Assert.Contains("#53", html);
        Assert.DoesNotContain("#52", html);
        Assert.DoesNotContain("#54", html);
    }

    [Fact]
    public async Task ProcessingShipmentAndCompletionStatusesQueueCustomerEmails()
    {
        using var factory = new StoreFactory();
        factory.InitializeDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Orders.Add(new Order
            {
                Id = 55,
                Status = OrderStatus.Paid,
                TotalCents = 2500,
                CustomerEmail = "buyer@example.com",
                CheckoutToken = "tok55"
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateStoreClient();
        var loginToken = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        await client.PostAsync("/Account/Login", HttpTestHelpers.Form(loginToken,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));
        var formToken = await HttpTestHelpers.AntiforgeryToken(client, "/Order/Details/55");

        async Task UpdateStatusAndSendEmail(OrderStatus status, params (string Key, string Value)[] extraFields)
        {
            var fields = new List<(string Key, string Value)> { ("id", "55"), ("newStatus", status.ToString()) };
            fields.AddRange(extraFields);
            Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/Order/UpdateStatus",
                HttpTestHelpers.Form(formToken, fields.ToArray()))).StatusCode);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var notification = await db.OrderNotifications.SingleAsync(n => n.OrderId == 55 && n.Kind == $"Status:{status}");
            Assert.NotNull(notification.SentAtUtc);
            Assert.Null(notification.LastError);
        }

        await UpdateStatusAndSendEmail(OrderStatus.Processing);
        await UpdateStatusAndSendEmail(OrderStatus.Shipped,
            ("carrier", "Manual Carrier"), ("trackingNumber", "TRACK-55"));
        await UpdateStatusAndSendEmail(OrderStatus.Completed);

        Assert.Equal(new[]
        {
            (55, OrderStatus.Processing),
            (55, OrderStatus.Shipped),
            (55, OrderStatus.Completed)
        }, factory.EmailService.OrderStatusEmails);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(3, await db.OrderNotifications.CountAsync(n => n.OrderId == 55));
        }
    }

    [Fact]
    public async Task Repeated_status_selection_does_not_send_duplicate_email()
    {
        using var factory = new StoreFactory();
        factory.InitializeDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Orders.Add(new Order
            {
                Id = 56, Status = OrderStatus.Paid, CustomerEmail = "buyer@example.com",
                CheckoutToken = "tok56"
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateStoreClient();
        var loginToken = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        await client.PostAsync("/Account/Login", HttpTestHelpers.Form(loginToken,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));
        var formToken = await HttpTestHelpers.AntiforgeryToken(client, "/Order/Details/56");
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/Order/UpdateStatus",
            HttpTestHelpers.Form(formToken, ("id", "56"), ("newStatus", "Processing")))).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/Order/UpdateStatus",
            HttpTestHelpers.Form(formToken, ("id", "56"), ("newStatus", "Processing")))).StatusCode);
        Assert.Single(factory.EmailService.OrderStatusEmails);
        Assert.Equal((56, OrderStatus.Processing), Assert.Single(factory.EmailService.OrderStatusEmails));
        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Single(await verifyDb.OrderNotifications.Where(n => n.OrderId == 56).ToListAsync());
    }

    [Fact]
    public async Task Failed_email_is_recorded_and_shown_in_bootstrap_alert()
    {
        using var factory = new StoreFactory();
        factory.EmailService.OrderStatusEmailFailure = new InvalidOperationException("SMTP unavailable");
        factory.InitializeDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Orders.Add(new Order
            {
                Id = 57, Status = OrderStatus.Paid, CustomerEmail = "buyer@example.com",
                CheckoutToken = "tok57"
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateStoreClient();
        var loginToken = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        await client.PostAsync("/Account/Login", HttpTestHelpers.Form(loginToken,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));
        var formToken = await HttpTestHelpers.AntiforgeryToken(client, "/Order/Details/57");
        var response = await client.PostAsync("/Order/UpdateStatus",
            HttpTestHelpers.Form(formToken, ("id", "57"), ("newStatus", "Processing")));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var details = await client.GetAsync(response.Headers.Location!);
        var html = await details.Content.ReadAsStringAsync();
        Assert.Contains("alert-warning", html);
        Assert.Contains("SMTP unavailable", html);
        using var verifyScope = factory.Services.CreateScope();
        var notification = await verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .OrderNotifications.SingleAsync(n => n.OrderId == 57);
        Assert.Null(notification.SentAtUtc);
        Assert.Contains("SMTP unavailable", notification.LastError);

        factory.EmailService.OrderStatusEmailFailure = null;
        var retryToken = await HttpTestHelpers.AntiforgeryToken(client, "/Order/Details/57");
        var retry = await client.PostAsync("/Order/RetryNotification",
            HttpTestHelpers.Form(retryToken, ("id", notification.Id.ToString())));
        Assert.Equal(HttpStatusCode.Redirect, retry.StatusCode);
        using var retryScope = factory.Services.CreateScope();
        var retried = await retryScope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .OrderNotifications.SingleAsync(n => n.OrderId == 57);
        Assert.NotNull(retried.SentAtUtc);
        Assert.Null(retried.LastError);
    }

}

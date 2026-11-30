using System.Net;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using Xunit;

namespace ThreeDPrintStore.Tests;

[CollectionDefinition("Stripe isolation", DisableParallelization = true)]
public class StripeIsolationCollection { }

[Collection("Stripe isolation")]
public class QuotePaymentTests
{
    [Fact]
    public async Task Quote_email_failure_shows_exception_and_smtp_configuration_in_development()
    {
        using var factory = new StoreFactory();
        factory.EmailService.QuoteEmailFailure = new InvalidOperationException("SMTP authentication rejected.");
        using var client = factory.CreateStoreClient();
        factory.InitializeDatabase();

        int requestId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var request = new PrintRequest
            {
                CustomerName = "Buyer",
                CustomerEmail = "buyer@example.com",
                ProjectDescription = "Custom model",
                RequestedColorsCount = 1,
                Status = QuoteStatus.PendingReview,
                Quote = new PrintQuote
                {
                    FilamentGrams = 100,
                    EstimatedPrintHours = 2,
                    ColorCount = 1,
                    MaterialCostPerGram = 0.05m,
                    MaterialSubtotal = 5,
                    LaborMachineSubtotal = 10,
                    MultiColorSurcharge = 0,
                    BaseHandlingFee = 3,
                    FinalTotalPrice = 18
                }
            };
            db.PrintRequests.Add(request);
            await db.SaveChangesAsync();
            requestId = request.Id;
        }

        var loginToken = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        await client.PostAsync("/Account/Login", HttpTestHelpers.Form(loginToken,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));
        var token = await HttpTestHelpers.AntiforgeryToken(client, $"/Quote/Details/{requestId}");

        var response = await client.PostAsync("/Quote/SendEmailQuote", HttpTestHelpers.Form(token,
            ("requestId", requestId.ToString(CultureInfo.InvariantCulture))));
        var details = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("SMTP authentication rejected.", details);
        Assert.Contains("System.InvalidOperationException", details);
        Assert.Contains("Effective SMTP settings", details);
        Assert.Contains("Host:", details);
        Assert.Contains("Port:", details);
        Assert.Contains("Username:", details);
        Assert.Contains("Password:", details);
        Assert.Contains("SenderEmail:", details);
        Assert.DoesNotContain(StoreFactory.Password, details);
    }

    [Fact]
    public async Task Admin_can_quote_send_and_customer_can_pay_via_a_single_order()
    {
        using var factory = new StoreFactory();
        using var client = factory.CreateStoreClient();
        factory.InitializeDatabase();
        int requestId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var request = new PrintRequest
            {
                CustomerName = "Buyer",
                CustomerEmail = "buyer@example.com",
                ProjectDescription = "Custom model",
                RequestedColorsCount = 2,
                Status = QuoteStatus.PendingReview
            };
            db.PrintRequests.Add(request);
            await db.SaveChangesAsync();
            requestId = request.Id;
        }

        var loginToken = await HttpTestHelpers.AntiforgeryToken(client, "/Account/Login");
        var login = await client.PostAsync("/Account/Login", HttpTestHelpers.Form(loginToken,
            ("Username", StoreFactory.Username), ("Password", StoreFactory.Password)));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var detailsUrl = $"/Quote/Details/{requestId}";
        var token = await HttpTestHelpers.AntiforgeryToken(client, detailsUrl);
        var generate = await client.PostAsync("/Quote/GenerateQuote", HttpTestHelpers.Form(token,
            ("PrintRequestId", requestId.ToString(CultureInfo.InvariantCulture)),
            ("ColorCount", "2"), ("FilamentGrams", "100"), ("EstimatedPrintHours", "2"),
            ("MaterialCostPerGram", "0.05"), ("HourlyMachineRate", "5"),
            ("MultiColorFeePerColor", "2.5"), ("BaseHandlingFee", "3")));
        Assert.Equal(HttpStatusCode.Redirect, generate.StatusCode);
        var details = await client.GetAsync(detailsUrl);
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        var detailsHtml = await details.Content.ReadAsStringAsync();
        Assert.Contains("Generated Quote Breakdown", detailsHtml);
        Assert.Contains("Send Quote to Customer", detailsHtml);

        var withoutCsrf = await client.PostAsync("/Quote/SendEmailQuote", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["requestId"] = requestId.ToString(CultureInfo.InvariantCulture) }));
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        for (var i = 0; i < 2; i++)
        {
            var sent = await client.PostAsync("/Quote/SendEmailQuote", HttpTestHelpers.Form(token,
                ("requestId", requestId.ToString(CultureInfo.InvariantCulture))));
            Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        }
        Assert.Equal(2, factory.EmailService.QuoteEmailsSent);

        string orderToken;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(QuoteStatus.QuoteSent, (await db.PrintRequests.SingleAsync()).Status);
            var order = await db.Orders.Include(o => o.Items).SingleAsync();
            Assert.Equal(requestId, order.PrintRequestId);
            Assert.Equal(2050, order.SubtotalCents);
            Assert.Equal(895, order.ShippingCents);
            Assert.Equal(2945, order.TotalCents);
            Assert.Equal(OrderStatus.PendingPayment, order.Status);
            orderToken = order.CheckoutToken;
        }

        using var anonymous = factory.CreateStoreClient();
        var oldStripeClient = Stripe.StripeConfiguration.StripeClient;
        using var handler = new FakeStripeHandler();
        using var fakeHttp = new HttpClient(handler);
        try
        {
            Stripe.StripeConfiguration.StripeClient = new Stripe.StripeClient(
                "sk_test_offline", httpClient: new Stripe.SystemNetHttpClient(fakeHttp, maxNetworkRetries: 0));
            Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/Quote/PayQuote?token=bad")).StatusCode);
            var payment = await anonymous.GetAsync($"/Quote/PayQuote?token={orderToken}");
            Assert.Equal(HttpStatusCode.Redirect, payment.StatusCode);
            Assert.Equal("https://checkout.example/session", payment.Headers.Location?.ToString());
            Assert.True(payment.Headers.CacheControl?.NoStore);
        }
        finally { Stripe.StripeConfiguration.StripeClient = oldStripeClient; }

        using var finalScope = factory.Services.CreateScope();
        var finalOrder = await finalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Orders.SingleAsync();
        Assert.Equal("cs_test_offline", finalOrder.StripeSessionId);
    }

    private sealed class FakeStripeHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"id\":\"cs_test_offline\",\"object\":\"checkout.session\",\"url\":\"https://checkout.example/session\"}", Encoding.UTF8, "application/json")
            });
        }
    }
}

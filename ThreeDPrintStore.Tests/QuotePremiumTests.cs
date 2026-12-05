using System.Net;
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;
using Xunit;

namespace ThreeDPrintStore.Tests;

[Collection("Stripe isolation")]
public class QuotePremiumTests
{
    [Fact]
    public async Task Permission_is_required_and_old_requests_are_not_shown_as_confirmed()
    {
        var input = new PrintRequestInput
        {
            CustomerName = "Buyer", CustomerEmail = "buyer@example.com", ProjectDescription = "Custom"
        };
        var results = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true));
        Assert.Contains(results, result => result.MemberNames.Contains(nameof(input.FilePermissionConfirmed)));

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var submission = new PrintRequestSubmission(db, new TestEnvironment(), new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<InvalidDataException>(() => submission.SaveAsync(input, default));
        Assert.Empty(await db.PrintRequests.ToListAsync());
        Assert.Contains("Permission to print: Not recorded", QuoteEmailTemplate.RequestDetails(new PrintRequest()));
    }

    [Theory]
    [InlineData(false, 4500, 699)]
    [InlineData(true, 5500, 0)]
    public async Task Request_quote_and_checkout_use_the_same_premium_details_and_amount(bool premium, long subtotal, long shipping)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var email = new RecordingEmail();
        var controller = new QuoteController(db, email, new TestEnvironment(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Store:PublicOrigin"] = "https://shop.example" }).Build(),
            NullLogger<QuoteController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var input = new PrintRequestInput
        {
            CustomerName = "Buyer", CustomerEmail = "buyer@example.com", ProjectDescription = "<model>",
            RequestedColorsCount = 2, PremiumCacheDrop = premium, FilePermissionConfirmed = true,
            SponsorName = " Sponsor ", SocialHandle = " @handle ", SponsorMessage = " Hello "
        };
        Assert.IsType<RedirectToActionResult>(await controller.RequestForm(input, default));
        var request = await db.PrintRequests.SingleAsync();
        Assert.Equal(premium, request.PremiumCacheDrop);
        Assert.True(request.FilePermissionConfirmed);
        Assert.Equal(request.SubmittedAt, request.FilePermissionConfirmedAtUtc);
        Assert.Equal(premium ? "Sponsor" : null, request.SponsorName);
        Assert.Equal(premium ? "@handle" : null, request.SocialHandle);
        Assert.Equal(premium ? "Hello" : null, request.SponsorMessage);
        Assert.Equal(request.Id, email.ConfirmationId);
        Assert.Equal(request.Id, email.NotificationId);

        var generated = await controller.GenerateQuote(new QuoteCalculationInput(
            request.Id, 100, 2, 2, 0.1m, 10, 5, 10));
        Assert.IsType<RedirectToActionResult>(generated);
        Assert.IsType<RedirectToActionResult>(await controller.SendEmailQuote(request.Id));
        var order = await db.Orders.Include(o => o.Items).SingleAsync();
        Assert.Equal(subtotal, order.SubtotalCents);
        Assert.Equal(shipping, order.ShippingCents);
        Assert.Equal(subtotal + shipping, order.TotalCents);
        Assert.Equal(subtotal, order.Items.Sum(i => i.UnitPriceCents * i.Quantity));
        Assert.Equal(premium, order.PremiumCacheDrop);
        Assert.Equal(premium ? "Sponsor" : null, order.SponsorName);
        Assert.Contains(order.CheckoutToken, email.CheckoutUrl);
        Assert.Equal(premium ? 2 : 1, order.Items.Count);
        var quoteHtml = QuoteEmailTemplate.QuoteDetails(request, request.Quote!, email.CheckoutUrl!);
        Assert.Contains(premium ? "Subtotal: $55.00" : "Subtotal: $45.00", quoteHtml);
        Assert.Contains("&lt;model&gt;", quoteHtml);
        Assert.Contains(premium ? "Premium Cache Drop: Yes" : "Premium Cache Drop: No", quoteHtml);
        Assert.Contains($"Confirmed ({request.SubmittedAt:yyyy-MM-dd HH:mm:ss} UTC)", quoteHtml);
        Assert.Contains("hold the print shop harmless", quoteHtml);

        var oldClient = Stripe.StripeConfiguration.StripeClient;
        using var handler = new StripeHandler();
        using var http = new HttpClient(handler);
        try
        {
            Stripe.StripeConfiguration.StripeClient = new Stripe.StripeClient("sk_test_offline",
                httpClient: new Stripe.SystemNetHttpClient(http, maxNetworkRetries: 0));
            Assert.IsType<RedirectResult>(await controller.PayQuote(order.CheckoutToken));
            var body = WebUtility.UrlDecode(handler.Body);
            Assert.Contains("[unit_amount]=4500", body);
            Assert.Equal(premium, body.Contains("[unit_amount]=1000"));
        }
        finally { Stripe.StripeConfiguration.StripeClient = oldClient; }

        var payload = JsonSerializer.Serialize(new
        {
            id = "evt_quote_test", @object = "event", api_version = Stripe.StripeConfiguration.ApiVersion,
            type = "checkout.session.completed",
            data = new { @object = new
            {
                id = "cs_test_offline", @object = "checkout.session", mode = "payment", payment_status = "paid",
                currency = "usd", amount_total = order.TotalCents, payment_intent = "pi_test",
                metadata = new Dictionary<string, string> { ["order_id"] = order.Id.ToString(), ["order_token"] = order.CheckoutToken },
                customer_details = new { email = "buyer@example.com" },
                collected_information = new { shipping_details = new
                {
                    name = "Buyer", address = new { line1 = "1 Test St", city = "Albuquerque", state = "NM", postal_code = "87101", country = "US" }
                } }
            } }
        });
        var webhook = new StripeWebhookService(db, NullLogger<StripeWebhookService>.Instance);
        Assert.True(await webhook.ProcessWebhookEventAsync(Stripe.EventUtility.ParseEvent(payload)));
        db.ChangeTracker.Clear();
        Assert.Equal(OrderStatus.Paid, (await db.Orders.SingleAsync()).Status);
        Assert.Equal(QuoteStatus.Paid, (await db.PrintRequests.SingleAsync()).Status);
    }

    [Fact]
    public void Request_email_escapes_content_and_reports_uploads()
    {
        var html = QuoteEmailTemplate.RequestDetails(new PrintRequest
        {
            CustomerName = "<script>", CustomerEmail = "buyer@example.com", ProjectDescription = "custom",
            FilePath = "private.stl", ReferenceImagePath = "private.png", PremiumCacheDrop = true,
            SponsorMessage = "<message>"
        });
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("&lt;message&gt;", html);
        Assert.Contains("Model file: Uploaded", html);
        Assert.Contains("Reference image: Uploaded", html);
        Assert.DoesNotContain("private.stl", html);
    }

    private sealed class RecordingEmail : IEmailService
    {
        public int ConfirmationId { get; private set; }
        public int NotificationId { get; private set; }
        public string? CheckoutUrl { get; private set; }
        public Task SendSubmissionConfirmationAsync(PrintRequest request) { ConfirmationId = request.Id; return Task.CompletedTask; }
        public Task SendSubmissionNotificationAsync(PrintRequest request) { NotificationId = request.Id; return Task.CompletedTask; }
        public Task SendEmailAsync(PrintRequest request, PrintQuote quote, string stripeCheckoutUrl) { CheckoutUrl = stripeCheckoutUrl; return Task.CompletedTask; }
        public Task SendOrderStatusNotificationAsync(Order order, OrderStatus status) => Task.CompletedTask;
    }

    private sealed class StripeHandler : HttpMessageHandler
    {
        public string Body { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"id\":\"cs_test_offline\",\"object\":\"checkout.session\",\"url\":\"https://checkout.example/session\"}", Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "ThreeDPrintStore";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}

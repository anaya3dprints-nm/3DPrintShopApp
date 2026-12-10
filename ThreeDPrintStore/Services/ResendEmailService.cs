using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services
{
    public class ResendEmailService : IEmailService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;

        public ResendEmailService(HttpClient httpClient, IConfiguration configuration)
        {
            _httpClient = httpClient;
            _configuration = configuration;
        }

        public async Task SendEmailAsync(PrintRequest request, PrintQuote quote, string stripeCheckoutUrl)
        {
            var subject = $"Your 3D Print Quote is Ready! (Order #{request.Id})";
            var html = QuoteEmailTemplate.QuoteDetails(request, quote, stripeCheckoutUrl);
            await SendViaResendAsync(request.CustomerEmail, subject, html);
        }

        public async Task SendSubmissionConfirmationAsync(PrintRequest request)
        {
            var subject = "I Received Your 3D Print Request";
            var html = $@"
                <h2>Thank You, {HtmlEncoder.Default.Encode(request.CustomerName)}!</h2>
                <p>I have received your custom 3D print request.</p>
                {QuoteEmailTemplate.RequestDetails(request)}
                <p>I will review the details and send you a quote as soon as possible.</p>
            ";
            await SendViaResendAsync(request.CustomerEmail, subject, html);
        }

        public async Task SendSubmissionNotificationAsync(PrintRequest request)
        {
            var senderEmail = RequiredEmailSetting("SenderEmail");
            var recipient = _configuration["EmailSettings:QuoteRequestRecipient"];
            var toEmail = string.IsNullOrWhiteSpace(recipient) ? senderEmail : recipient;

            var subject = $"New 3D print request #{request.Id}";
            var html = QuoteEmailTemplate.RequestDetails(request) +
                       "<p>Sign in to the admin requests page to review the request, download uploaded files, and generate a quote.</p>";

            await SendViaResendAsync(toEmail, subject, html, replyTo: request.CustomerEmail);
        }

        public async Task SendOrderStatusNotificationAsync(Order order, OrderStatus status)
        {
            if (string.IsNullOrWhiteSpace(order.CustomerEmail))
                throw new InvalidOperationException("The order has no customer email address.");

            var (subject, htmlBody) = OrderStatusEmailTemplate.For(order, status);
            await SendViaResendAsync(order.CustomerEmail, subject, htmlBody);
        }

        private async Task SendViaResendAsync(string toEmail, string subject, string htmlBody, string? replyTo = null)
        {
            var apiKey = RequiredEmailSetting("ResendApiKey");
            var senderName = _configuration["EmailSettings:SenderName"] ?? "Anaya 3D Prints";
            var senderEmail = RequiredEmailSetting("SenderEmail");

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://resend.com");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = JsonContent.Create(new ResendEmailPayload
            {
                From = $"{senderName} <{senderEmail}>",
                To = new[] { toEmail },
                ReplyTo = replyTo,
                Subject = subject,
                Html = htmlBody
            });

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                throw new InvalidOperationException($"Resend API failed ({(int)response.StatusCode}): {errorBody}");
            }
        }

        private string RequiredEmailSetting(string name) =>
            !string.IsNullOrWhiteSpace(_configuration[$"EmailSettings:{name}"])
                ? _configuration[$"EmailSettings:{name}"]!
                : throw new InvalidOperationException($"EmailSettings:{name} is not configured.");

        private sealed class ResendEmailPayload
        {
            [JsonPropertyName("from")]
            public string From { get; set; } = "";

            [JsonPropertyName("to")]
            public string[] To { get; set; } = Array.Empty<string>();

            [JsonPropertyName("reply_to")]
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string? ReplyTo { get; set; }

            [JsonPropertyName("subject")]
            public string Subject { get; set; } = "";

            [JsonPropertyName("html")]
            public string Html { get; set; } = "";
        }
    }
}

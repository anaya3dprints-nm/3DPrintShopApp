using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services
{
    public class ResendEmailService : IEmailService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<ResendEmailService> _logger;

        public ResendEmailService(HttpClient httpClient, IConfiguration configuration, ILogger<ResendEmailService> logger)
        {
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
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
            var senderEmail = GetConfiguredEmailSetting("SenderEmail");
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
            var apiKey = _configuration["EmailSettings:ResendApiKey"];
            
            // Check if API key is missing or empty
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                _logger.LogWarning(
                    "Email send skipped: EmailSettings:ResendApiKey is not configured. " +
                    "To: {ToEmail}, Subject: {Subject}. " +
                    "Please set EmailSettings__ResendApiKey environment variable on Render.",
                    toEmail, subject);
                return;
            }

            var senderName = _configuration["EmailSettings:SenderName"] ?? "Anaya 3D Prints";
            var senderEmail = GetConfiguredEmailSetting("SenderEmail");

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = JsonContent.Create(new ResendEmailPayload
            {
                From = $"{senderName} <{senderEmail}>",
                To = new[] { toEmail },
                ReplyTo = replyTo,
                Subject = subject,
                Html = htmlBody
            });

            try
            {
                using var response = await _httpClient.SendAsync(request);
                
                if (!response.IsSuccessStatusCode)
                {
                    var errorBody = await response.Content.ReadAsStringAsync();
                    
                    // Log at appropriate level based on status code
                    if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    {
                        _logger.LogError(
                            "Resend API authentication failed (401). " +
                            "To: {ToEmail}, Subject: {Subject}, Error: {ErrorBody}. " +
                            "Please verify EmailSettings__ResendApiKey is correct.",
                            toEmail, subject, errorBody);
                    }
                    else if ((int)response.StatusCode >= 500)
                    {
                        _logger.LogError(
                            "Resend API server error ({StatusCode}) sending email. " +
                            "To: {ToEmail}, Subject: {Subject}, Error: {ErrorBody}. " +
                            "This may be temporary; check Render logs later.",
                            (int)response.StatusCode, toEmail, subject, errorBody);
                    }
                    else
                    {
                        _logger.LogWarning(
                            "Resend API error ({StatusCode}) sending email. " +
                            "To: {ToEmail}, Subject: {Subject}, Error: {ErrorBody}",
                            (int)response.StatusCode, toEmail, subject, errorBody);
                    }
                    
                    // Don't throw - allow the caller's operation to succeed
                    // Admin will check logs to diagnose email delivery issues
                    return;
                }

                _logger.LogInformation(
                    "Email sent successfully via Resend. To: {ToEmail}, Subject: {Subject}",
                    toEmail, subject);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex,
                    "Network error sending email via Resend. " +
                    "To: {ToEmail}, Subject: {Subject}. " +
                    "Check if Render can reach api.resend.com",
                    toEmail, subject);
            }
            catch (OperationCanceledException ex)
            {
                _logger.LogError(ex,
                    "Email request to Resend timed out (30 seconds). " +
                    "To: {ToEmail}, Subject: {Subject}. " +
                    "Resend API may be slow or unreachable.",
                    toEmail, subject);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Unexpected error sending email via Resend. " +
                    "To: {ToEmail}, Subject: {Subject}",
                    toEmail, subject);
            }
        }

        private string GetConfiguredEmailSetting(string name)
        {
            var value = _configuration[$"EmailSettings:{name}"];
            if (string.IsNullOrWhiteSpace(value))
            {
                _logger.LogWarning(
                    "Missing email configuration: EmailSettings:{SettingName}. " +
                    "Set EmailSettings__{SettingName} environment variable on Render.",
                    name, name);
                return "";
            }
            return value;
        }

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

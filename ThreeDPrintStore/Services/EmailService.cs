using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using MailKit.Net.Smtp;
using MimeKit;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services
{
    public class MailKitEmailService : IEmailService
    {
        private readonly IConfiguration _configuration;

        public MailKitEmailService(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public async Task SendEmailAsync(PrintRequest request, PrintQuote quote, string stripeCheckoutUrl)
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Anaya 3D Prints", _configuration["EmailSettings:SenderEmail"] ?? ""));
            message.To.Add(new MailboxAddress(request.CustomerName, request.CustomerEmail));
            message.Subject = $"Your 3D Print Quote is Ready! (Order #{request.Id})";

            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = $@"
                    <h2>Hello {HtmlEncoder.Default.Encode(request.CustomerName)},</h2>
                    <p>We've reviewed your 3D printing request and calculated your final quote based on your file specifications.</p>
                    
                    <h3>Pricing Breakdown:</h3>
                    <ul>
                        <li><strong>Filament Weight:</strong> {quote.FilamentGrams}g (${quote.MaterialSubtotal:N2})</li>
                        <li><strong>Machine Print Time:</strong> {quote.EstimatedPrintHours} hrs (${quote.LaborMachineSubtotal:N2})</li>
                        <li><strong>Color Count Surcharge:</strong> {quote.ColorCount} colors (${quote.MultiColorSurcharge:N2})</li>
                        <li><strong>Handling & Setup:</strong> ${quote.BaseHandlingFee:N2}</li>
                    </ul>
                    
                    <h3>Total Price: ${quote.FinalTotalPrice:N2}</h3>
                    <p>US shipping is added at checkout ($8.95, free when the quote is $50 or more).</p>
                    
                    <p>Ready to move forward? Click the link below to securely complete your payment via Stripe and kick off production:</p>
                    <p><a href='{HtmlEncoder.Default.Encode(stripeCheckoutUrl)}' style='background: #4F46E5; color: white; padding: 10px 20px; text-decoration: none; border-radius: 5px;'>Pay Now & Start Printing</a></p>
                    
                    <p>Thank you for choosing Anaya 3D Prints!</p>
                "
            };

            message.Body = bodyBuilder.ToMessageBody();

            using var client = new SmtpClient();
            await client.ConnectAsync(
                _configuration["EmailSettings:Host"] ?? "", 
                int.Parse(_configuration["EmailSettings:Port"] ?? "587"), 
                MailKit.Security.SecureSocketOptions.StartTls
            );
            
            await client.AuthenticateAsync(
                _configuration["EmailSettings:Username"] ?? "", 
                _configuration["EmailSettings:Password"] ?? ""
            );
            
            await client.SendAsync(message);
            await client.DisconnectAsync(true);
        }

        public async Task SendSubmissionConfirmationAsync(PrintRequest request)
        {
            var message = new MimeMessage();

            message.From.Add(new MailboxAddress(
                "Anaya 3D Prints",
                _configuration["EmailSettings:SenderEmail"] ?? ""));

            message.To.Add(new MailboxAddress(
                request.CustomerName,
                request.CustomerEmail));

            message.Subject = "We Received Your 3D Print Request";

            message.Body = new TextPart("html")
            {
                Text = $@"
                    <h2>Thank You, {HtmlEncoder.Default.Encode(request.CustomerName)}!</h2>
                    <p>We have received your custom 3D print request.</p>
                    <p>I will review the details and send you a quote as soon as possible.</p>
                "
            };

            using var client = new SmtpClient();

            await client.ConnectAsync(
                _configuration["EmailSettings:Host"] ?? "",
                int.Parse(_configuration["EmailSettings:Port"] ?? "587"),
                MailKit.Security.SecureSocketOptions.StartTls);

            await client.AuthenticateAsync(
                _configuration["EmailSettings:Username"] ?? "",
                _configuration["EmailSettings:Password"] ?? "");

            await client.SendAsync(message);
            await client.DisconnectAsync(true);

           
        }

        public async Task SendOrderStatusNotificationAsync(Order order, OrderStatus status)
        {
            if (string.IsNullOrWhiteSpace(order.CustomerEmail))
                throw new InvalidOperationException("The order has no customer email address.");

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(
                _configuration["EmailSettings:SenderName"] ?? "Anaya 3D Prints",
                RequiredEmailSetting("SenderEmail")));
            message.To.Add(new MailboxAddress("Customer", order.CustomerEmail));

            var (subject, htmlBody) = OrderStatusEmailTemplate.For(order, status);
            message.Subject = subject;
            message.Body = new TextPart("html") { Text = htmlBody };

            using var client = new SmtpClient();
            await client.ConnectAsync(RequiredEmailSetting("Host"), EmailPort(),
                MailKit.Security.SecureSocketOptions.StartTls);
            await client.AuthenticateAsync(RequiredEmailSetting("Username"), RequiredEmailSetting("Password"));
            await client.SendAsync(message);
            await client.DisconnectAsync(true);
        }

        private string RequiredEmailSetting(string name) =>
            !string.IsNullOrWhiteSpace(_configuration[$"EmailSettings:{name}"])
                ? _configuration[$"EmailSettings:{name}"]!
                : throw new InvalidOperationException($"EmailSettings:{name} is not configured.");

        private int EmailPort() =>
            int.TryParse(RequiredEmailSetting("Port"), out var port) && port is > 0 and <= 65535
                ? port
                : throw new InvalidOperationException("EmailSettings:Port must be a valid TCP port.");
    }
}

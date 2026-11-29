using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using MailKit.Net.Smtp;
using MimeKit;
using ThreeDPrintStore.Models;
using System.Text.Encodings.Web;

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

        public async Task SendOrderStatusNotificationAsync(Order order)
        {
            if (string.IsNullOrEmpty(order.CustomerEmail))
                return;

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Anaya 3D Prints", _configuration["EmailSettings:SenderEmail"] ?? ""));
            message.To.Add(new MailboxAddress("Customer", order.CustomerEmail));

            var (subject, htmlBody) = GetStatusEmailContent(order);
            message.Subject = subject;
            message.Body = new TextPart("html") { Text = htmlBody };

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

        private (string subject, string htmlBody) GetStatusEmailContent(Order order)
        {
            return order.Status switch
            {
                OrderStatus.Paid => (
                    $"Order #{order.Id} Confirmed - Production Starting Soon",
                    $@"
                        <h2>Thank You for Your Purchase!</h2>
                        <p>Your order <strong>#{order.Id}</strong> has been received and payment confirmed.</p>
                        <p>Your order is now being prepared for production. We'll notify you as soon as your items ship.</p>
                        <hr style='border: none; border-top: 1px solid #ddd; margin: 20px 0;'>
                        <p style='color: #666; font-size: 14px;'>If you have any questions, please don't hesitate to contact us.</p>
                        <p style='color: #666; font-size: 14px;'>Anaya 3D Prints</p>
                    "
                ),
                OrderStatus.Shipped => (
                    $"Order #{order.Id} Has Shipped!",
                    GenerateShipmentEmailContent(order)
                ),
                OrderStatus.Completed => (
                    $"Order #{order.Id} Delivered",
                    $@"
                        <h2>Your Order Has Arrived!</h2>
                        <p>Your order <strong>#{order.Id}</strong> has been delivered.</p>
                        <p>We hope you're enjoying your 3D printed items! If you have any feedback or need anything else, we'd love to hear from you.</p>
                        <hr style='border: none; border-top: 1px solid #ddd; margin: 20px 0;'>
                        <p style='color: #666; font-size: 14px;'>Thank you for your business!</p>
                        <p style='color: #666; font-size: 14px;'>Anaya 3D Prints</p>
                    "
                ),
                _ => ("Order Update", $"<p>Order #{order.Id} status: {order.Status}</p>")
            };
        }

        private string GenerateShipmentEmailContent(Order order)
        {
            var trackingInfo = "";
            if (!string.IsNullOrEmpty(order.TrackingNumber))
            {
                var trackingUrl = Models.Carriers.TrackingUrl(order.ShippingCarrier, order.TrackingNumber);
                trackingInfo = $@"
                    <p><strong>Tracking Number:</strong> {HtmlEncoder.Default.Encode(order.TrackingNumber)}</p>
                    <p><strong>Carrier:</strong> {HtmlEncoder.Default.Encode(order.ShippingCarrier ?? "Unknown")}</p>";
                if (!string.IsNullOrEmpty(trackingUrl))
                {
                    trackingInfo += $"<p><a href='{HtmlEncoder.Default.Encode(trackingUrl)}' style='color: #4F46E5; text-decoration: none;'>Track Your Package</a></p>";
                }
            }

            return $@"
                <h2>Your Order is on the Way!</h2>
                <p>Your order <strong>#{order.Id}</strong> has shipped and is on its way to you.</p>
                {trackingInfo}
                <hr style='border: none; border-top: 1px solid #ddd; margin: 20px 0;'>
                <p style='color: #666; font-size: 14px;'>You can track your package using the information above. If you have any questions, please let us know.</p>
                <p style='color: #666; font-size: 14px;'>Anaya 3D Prints</p>
            ";
        }
    }
}

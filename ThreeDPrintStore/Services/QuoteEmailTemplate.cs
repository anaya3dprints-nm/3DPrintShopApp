using System.Text.Encodings.Web;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services;

public static class QuoteEmailTemplate
{
    public static string RequestDetails(PrintRequest request)
    {
        static string Encode(string? value) => HtmlEncoder.Default.Encode(value ?? "");
        var premiumDetails = request.PremiumCacheDrop
            ? $@"<li>Sponsor name: {Encode(request.SponsorName)}</li>
                 <li>Social handle: {Encode(request.SocialHandle)}</li>
                 <li>Message: {Encode(request.SponsorMessage)}</li>"
            : "";
        return $@"<h3>Request #{request.Id}</h3>
            <ul>
                <li>Name: {Encode(request.CustomerName)}</li>
                <li>Email: {Encode(request.CustomerEmail)}</li>
                <li>Description: {Encode(request.ProjectDescription)}</li>
                <li>Colors: {request.RequestedColorsCount}</li>
                <li>Material: {Encode(request.MaterialType)}</li>
                <li>Model file: {(string.IsNullOrEmpty(request.FilePath) ? "Not provided" : "Uploaded")}</li>
                <li>Reference image: {(string.IsNullOrEmpty(request.ReferenceImagePath) ? "Not provided" : "Uploaded")}</li>
                <li>Permission to print: {(request.FilePermissionConfirmed && request.FilePermissionConfirmedAtUtc.HasValue
                    ? $"Confirmed ({request.FilePermissionConfirmedAtUtc.Value:yyyy-MM-dd HH:mm:ss} UTC) - I own the design or have the creator's permission, and I hold the print shop harmless for rights issues."
                    : "Not recorded")}</li>
                <li>Premium Cache Drop: {(request.PremiumCacheDrop ? "Yes (+$10.00)" : "No")}</li>
                {premiumDetails}
            </ul>";
    }

    public static string QuoteDetails(PrintRequest request, PrintQuote quote, string checkoutUrl)
    {
        var premium = request.PremiumCacheDrop
            ? $"<li><strong>Premium Cache Drop:</strong> ${QuotePricing.PremiumCacheDropPrice:N2}</li>"
            : "";
        var subtotal = quote.FinalTotalPrice + (request.PremiumCacheDrop ? QuotePricing.PremiumCacheDropPrice : 0m);
        return $@"
            <h2>Hello {HtmlEncoder.Default.Encode(request.CustomerName)},</h2>
            <p>Your 3D printing quote is ready.</p>
            {RequestDetails(request)}
            <h3>Pricing Breakdown:</h3>
            <ul>
                <li><strong>Filament Weight:</strong> {quote.FilamentGrams}g (${quote.MaterialSubtotal:N2})</li>
                <li><strong>Machine Print Time:</strong> {quote.EstimatedPrintHours} hrs (${quote.LaborMachineSubtotal:N2})</li>
                <li><strong>Color Count Surcharge:</strong> {quote.ColorCount} colors (${quote.MultiColorSurcharge:N2})</li>
                <li><strong>Handling &amp; Setup:</strong> ${quote.BaseHandlingFee:N2}</li>
                {premium}
            </ul>
            <h3>Subtotal: ${subtotal:N2}</h3>
            <p>US shipping is added at checkout ($6.99, free when the subtotal is $50 or more).</p>
            <p><a href='{HtmlEncoder.Default.Encode(checkoutUrl)}'>Pay Now &amp; Start Printing</a></p>
            <p>Thank you for choosing Anaya 3D Prints!</p>";
    }
}

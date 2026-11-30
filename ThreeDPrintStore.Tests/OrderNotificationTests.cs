using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;
using Xunit;

namespace ThreeDPrintStore.Tests;

public class OrderNotificationTests
{
    [Theory]
    [InlineData(OrderStatus.Paid, "Order #12 Payment Received", "Thank you for your purchase.")]
    [InlineData(OrderStatus.Processing, "Order #12 Is Being Prepared", "currently being prepared for shipment")]
    [InlineData(OrderStatus.Completed, "Order #12 Delivered", "Thank you for shopping with us.")]
    [InlineData(OrderStatus.Cancelled, "Order #12 Cancelled", "Your order has been cancelled.")]
    [InlineData(OrderStatus.Refunded, "Order #12 Refunded", "Your refund has been processed.")]
    public void Status_templates_have_requested_subject_and_message(
        OrderStatus status, string subject, string bodyText)
    {
        var template = OrderStatusEmailTemplate.For(new Order { Id = 12 }, status);

        Assert.Equal(subject, template.Subject);
        Assert.Contains(bodyText, template.HtmlBody);
    }

    [Theory]
    [InlineData("USPS", "tools.usps.com")]
    [InlineData("UPS", "www.ups.com")]
    [InlineData("FedEx", "www.fedex.com")]
    public void Shipment_template_includes_tracking_link_for_supported_carriers(
        string carrier, string trackingHost)
    {
        var template = OrderStatusEmailTemplate.For(new Order
        {
            Id = 12,
            ShippingCarrier = carrier,
            TrackingNumber = "TRACK-123"
        }, OrderStatus.Shipped);

        Assert.Equal("Order #12 Has Shipped", template.Subject);
        Assert.Contains($"Carrier: {carrier}", template.HtmlBody);
        Assert.Contains("Tracking Number: TRACK-123", template.HtmlBody);
        Assert.Contains(trackingHost, template.HtmlBody);
    }

    [Fact]
    public void Shipment_template_does_not_link_unknown_carrier()
    {
        var template = OrderStatusEmailTemplate.For(new Order
        {
            ShippingCarrier = "Local Courier",
            TrackingNumber = "TRACK-123"
        }, OrderStatus.Shipped);

        Assert.Contains("Carrier: Local Courier", template.HtmlBody);
        Assert.Contains("Tracking Number: TRACK-123", template.HtmlBody);
        Assert.DoesNotContain("<a ", template.HtmlBody);
    }
}

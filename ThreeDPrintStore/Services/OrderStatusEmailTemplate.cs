using System.Text.Encodings.Web;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services;

public static class OrderStatusEmailTemplate
{
    public static (string Subject, string HtmlBody) For(Order order, OrderStatus status)
    {
        return status switch
        {
            OrderStatus.Paid => ($"Order #{order.Id} Payment Received",
                "<p>Thank you for your purchase.</p><p>We have received your payment and your order is now being prepared.</p>"),
            OrderStatus.Processing => ($"Order #{order.Id} Is Being Prepared",
                "<p>Your order is currently being prepared for shipment.</p>"),
            OrderStatus.Shipped => ($"Order #{order.Id} Has Shipped", ShipmentBody(order)),
            OrderStatus.Completed => ($"Order #{order.Id} Delivered",
                "<p>Your order has been completed.</p><p>Thank you for shopping with us.</p>"),
            OrderStatus.Cancelled => ($"Order #{order.Id} Cancelled",
                "<p>Your order has been cancelled.</p>"),
            OrderStatus.Refunded => ($"Order #{order.Id} Refunded",
                "<p>Your refund has been processed.</p>"),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status,
                "This order status does not have a customer email template.")
        };
    }

    private static string ShipmentBody(Order order)
    {
        var carrier = HtmlEncoder.Default.Encode(order.ShippingCarrier ?? "");
        var trackingNumber = HtmlEncoder.Default.Encode(order.TrackingNumber ?? "");
        var trackingUrl = Carriers.TrackingUrl(order.ShippingCarrier, order.TrackingNumber);
        var link = trackingUrl == null
            ? ""
            : $"<p><a href=\"{HtmlEncoder.Default.Encode(trackingUrl)}\">Track your package</a></p>";
        return $"<p>Your order has shipped.</p><p>Carrier: {carrier}</p>" +
               $"<p>Tracking Number: {trackingNumber}</p>{link}";
    }
}

namespace ThreeDPrintStore.Models;

public class OrderDashboardViewModel
{
    public List<Order> Orders { get; set; } = new();
    public int TotalOrders { get; set; }
    public long RevenueCents { get; set; }
    public int PendingOrders { get; set; }
    public int ProcessingOrders { get; set; }
    public int ShippedOrders { get; set; }
    public int? OrderNumber { get; set; }
    public string? CustomerEmail { get; set; }
    public OrderStatus? Status { get; set; }
    public string Sort { get; set; } = "newest";
    public int Page { get; set; }
    public int PageCount { get; set; }
}

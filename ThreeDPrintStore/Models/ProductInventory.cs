namespace ThreeDPrintStore.Models;

public class ProductInventory
{
    public int ProductId { get; set; }
    public int QuantityAvailable { get; set; }
    public int QuantitySold { get; set; }
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}

using Microsoft.EntityFrameworkCore;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services;

public interface IInventoryService
{
    Task InitializeInventoryAsync(int productId, int initialQuantity);
    Task<ProductInventory?> GetInventoryAsync(int productId);
    Task EnsureAllProductsInitializedAsync();
}

public class InventoryService : IInventoryService
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<InventoryService> _logger;

    public InventoryService(ApplicationDbContext db, ILogger<InventoryService> logger)
        => (_db, _logger) = (db, logger);

    public async Task InitializeInventoryAsync(int productId, int initialQuantity)
    {
        var existing = await _db.ProductInventories.FirstOrDefaultAsync(p => p.ProductId == productId);
        if (existing != null) return;

        _db.ProductInventories.Add(new ProductInventory
        {
            ProductId = productId,
            QuantityAvailable = initialQuantity,
            QuantitySold = 0,
            LastUpdatedUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        _logger.LogInformation("Initialized inventory for product {ProductId} with {Quantity} units.", productId, initialQuantity);
    }

    public async Task<ProductInventory?> GetInventoryAsync(int productId) =>
        await _db.ProductInventories.FirstOrDefaultAsync(p => p.ProductId == productId);

    public async Task EnsureAllProductsInitializedAsync()
    {
        var products = ProductCatalog.Products;
        foreach (var product in products)
        {
            var inventory = await _db.ProductInventories.FirstOrDefaultAsync(p => p.ProductId == product.Id);
            if (inventory == null)
            {
                _db.ProductInventories.Add(new ProductInventory
                {
                    ProductId = product.Id,
                    QuantityAvailable = product.MaxQuantity * 10,
                    QuantitySold = 0,
                    LastUpdatedUtc = DateTime.UtcNow
                });
                _logger.LogInformation("Initialized inventory for product {ProductId} ({Name}) with {Quantity} units.", 
                    product.Id, product.Name, product.MaxQuantity * 10);
            }
        }
        await _db.SaveChangesAsync();
    }
}

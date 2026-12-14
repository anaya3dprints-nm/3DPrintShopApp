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
        var exists = await _db.ProductInventories.AsNoTracking().AnyAsync(p => p.ProductId == productId);
        if (exists) return;

        _db.ProductInventories.Add(new ProductInventory
        {
            ProductId = productId,
            QuantityAvailable = initialQuantity,
            QuantitySold = 0,
            LastUpdatedUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        _logger.LogDebug("Initialized inventory for product {ProductId} with {Quantity} units.", productId, initialQuantity);
    }

    public async Task<ProductInventory?> GetInventoryAsync(int productId) =>
        await _db.ProductInventories.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId);

    public async Task EnsureAllProductsInitializedAsync()
    {
        var products = ProductCatalog.Products;
        var existingIds = await _db.ProductInventories.AsNoTracking().Select(p => p.ProductId).ToHashSetAsync();
        
        var toAdd = products.Where(p => !existingIds.Contains(p.Id)).Select(product => new ProductInventory
        {
            ProductId = product.Id,
            QuantityAvailable = product.MaxQuantity * 10,
            QuantitySold = 0,
            LastUpdatedUtc = DateTime.UtcNow
        }).ToList();
        
        if (toAdd.Count > 0)
        {
            _db.ProductInventories.AddRange(toAdd);
            await _db.SaveChangesAsync();
            _logger.LogInformation("Initialized inventory for {Count} products.", toAdd.Count);
        }
    }
}

# Inventory System Analysis - 3D Print Shop App

## Current Status: ⚠️ No Dynamic Inventory Tracking

### Current Implementation
Your store **does NOT currently track inventory dynamically**. Here's what exists:

#### Products are Hard-Coded
The product catalog is defined in [ProductCatalog.cs](/workspaces/3DPrintShopApp/ThreeDPrintStore/Models/ProductCatalog.cs) as static products:

```csharp
public static readonly IReadOnlyList<CatalogProduct> Products = Array.AsReadOnly(new[]
{
    new CatalogProduct(1, "La Llorona Duck", 500, 99, "lallorona.jpg", ...),
    new CatalogProduct(2, "Roswell Alien Duck", 500, 5, "alien.jpg", ...),
    new CatalogProduct(3, "Green Chile Duck", 500, 99, "greenchile.jpg", ...),
    new CatalogProduct(4, "Red Chile Duck", 500, 5, "redchile.jpg", ...)
});
```

#### MaxQuantity is a Purchase Limit, NOT Inventory
The `MaxQuantity` field (5 or 99 per product) is **only** used to:
- Limit how many units a customer can add to their cart in a single transaction
- Prevent users from ordering more than this amount at once

**Example:** "Red Chile Duck" has `MaxQuantity: 5`, meaning customers can only buy up to 5 at a time, NOT that you have 5 items in stock.

### What Happens When a Payment is Received

When payment is confirmed via the Stripe webhook ([StripeWebhookController.cs](/workspaces/3DPrintShopApp/ThreeDPrintStore/Controllers/StripeWebhookController.cs)):

1. ✅ Order status changes from `PendingPayment` to `Paid`
2. ✅ Customer email and shipping address are saved
3. ✅ Shipping details are stored
4. ❌ **NO inventory is decremented or tracked**

The [CompleteOrder](/workspaces/3DPrintShopApp/ThreeDPrintStore/Controllers/StripeWebhookController.cs:60) method only updates:
- Order status
- Stripe session ID and payment intent ID
- Shipping information
- Creates a "Confirmation" notification

### Database Tables
Your database has:
- ✅ `Orders` - Stores completed orders with quantities
- ✅ `OrderItems` - Stores line items with product ID and quantity purchased
- ❌ **NO inventory/stock table** to track available quantities

## Recommendation: Implement Real Inventory Tracking

To properly track inventory, you should:

### Option 1: Simple Inventory Table (Recommended)
Create a database table to track stock levels:

```csharp
public class ProductInventory
{
    public int ProductId { get; set; }
    public int QuantityAvailable { get; set; }
    public int QuantitySold { get; set; }
    public DateTime LastUpdated { get; set; }
}
```

Then when payment is confirmed, decrement inventory:
```csharp
// In CompleteOrder webhook handler
var items = await _db.OrderItems.Where(i => i.OrderId == id).ToListAsync();
foreach (var item in items)
{
    await _db.ProductInventory
        .Where(p => p.ProductId == item.ProductId)
        .ExecuteUpdateAsync(s => 
            s.SetProperty(p => p.QuantityAvailable, p => p.QuantityAvailable - item.Quantity));
}
```

### Option 2: Track via ProductCatalog
If you want to avoid a database table, you could make products dynamic:
- Load from database instead of hardcoded array
- Include `QuantityAvailable` field
- Update on each successful payment

## Summary

| Feature | Status | Details |
|---------|--------|---------|
| **Payment Processing** | ✅ Working | Payments are confirmed and orders marked as Paid |
| **Inventory Tracking** | ❌ Not Implemented | No system tracks stock after purchases |
| **Stock Deduction** | ❌ Not Implemented | Inventory is never decremented on purchase |
| **Stock Display** | ⚠️ Limited | MaxQuantity shows purchase limits, not actual stock |

Your current setup works great for custom quote orders (PrintRequests), but catalog products don't track inventory.

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;

public class AdminOrdersController : Controller
{
    private readonly ApplicationDbContext _db;

    public AdminOrdersController(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        var orders = await _db.Orders
            .Include(o => o.Items)
            .OrderByDescending(o => o.Id)
            .ToListAsync();

        return View(orders);
    }

    public async Task<IActionResult> Details(int id)
{
    var order = await _db.Orders
        .Include(o => o.Items)
        .FirstOrDefaultAsync(o => o.Id == id);

    if (order == null)
        return NotFound();

    return View(order);
}
    [HttpPost]
public async Task<IActionResult> MarkShipped(
    int id,
    string trackingNumber,
    string carrier)
{
    var order =
        await _db.Orders.FindAsync(id);

    if (order == null)
        return NotFound();

    order.TrackingNumber = trackingNumber;
    order.ShippingCarrier = carrier;
    order.ShippedUtc = DateTime.UtcNow;

   order.Status = ThreeDPrintStore.Models.OrderStatus.Shipped;

    await _db.SaveChangesAsync();

    return RedirectToAction(
        nameof(Details),
        new { id });
}

}
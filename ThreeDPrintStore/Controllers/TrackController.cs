using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Controllers;

public class TrackController : Controller
{
    private readonly ApplicationDbContext _db;
    public TrackController(ApplicationDbContext db) => _db = db;

    [HttpGet]
    public IActionResult Index()
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        return View(new TrackViewModel());
        */
    }

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("OrderLookup")]
    public async Task<IActionResult> Index(int orderId, string? email)
    {
        // TEMPORARY: Redirect to Home for quote-request-only mode
        return RedirectToAction("Home", "Home");
        
        // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
        /*
        var model = new TrackViewModel { Searched = true };
        email = email?.Trim();
        if (!string.IsNullOrEmpty(email))
        {
            model.Order = await _db.Orders.AsNoTracking().Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == orderId && o.CustomerEmail != null &&
                    o.Status != OrderStatus.PendingPayment &&
                    o.CustomerEmail.ToLower() == email.ToLower());
        }
        return View(model);
        */
    }
}

public class TrackViewModel
{
    public bool Searched { get; set; }
    public Order? Order { get; set; }
}

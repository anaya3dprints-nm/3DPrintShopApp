using Microsoft.AspNetCore.Mvc;

namespace ThreeDPrintStore.Controllers
{
    public class CatalogController : Controller
    {
        [HttpGet]
        public IActionResult Index()
        {
            // TEMPORARY: Redirect to Home for quote-request-only mode
            return RedirectToAction("Home", "Home");
        
            // PRESERVED ORIGINAL CODE (restore by uncommenting and removing redirect above)
            /*
            return View();
            */
        }
    }
}

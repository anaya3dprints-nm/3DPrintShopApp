using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;
using ThreeDPrintStore.Services;

namespace ThreeDPrintStore.Controllers;

[Route("api/[controller]")]
[ApiController]
public class PrintRequestsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IWebHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;
    private readonly ILogger<PrintRequestsController> _logger;

    public PrintRequestsController(ApplicationDbContext db, IWebHostEnvironment environment, IConfiguration configuration,
        IEmailService emailService, ILogger<PrintRequestsController> logger)
    {
        _db = db;
        _environment = environment;
        _configuration = configuration;
        _emailService = emailService;
        _logger = logger;
    }

    [HttpGet("antiforgery")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult AntiforgeryToken([FromServices] IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { token = tokens.RequestToken, headerName = tokens.HeaderName, formFieldName = tokens.FormFieldName });
    }

    [HttpPost("submit")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(PrivateUploadStore.RequestLimit)]
    public async Task<IActionResult> SubmitPrintRequests([FromForm] PrintRequestInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        try
        {
            var request = await new PrintRequestSubmission(_db, _environment, _configuration).SaveAsync(input, cancellationToken);
            try { await _emailService.SendSubmissionConfirmationAsync(request); }
            catch (Exception ex) { _logger.LogError(ex, "Submission confirmation failed for request {RequestId}", request.Id); }
            try { await _emailService.SendSubmissionNotificationAsync(request); }
            catch (Exception ex) { _logger.LogError(ex, "Shop notification failed for request {RequestId}; review it in the admin requests page", request.Id); }
            return Ok(new { message = "Print request submitted successfully!", requestId = request.Id });
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError("File", ex.Message);
            return ValidationProblem(ModelState);
        }
    }
}

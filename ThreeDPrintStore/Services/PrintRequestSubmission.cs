using ThreeDPrintStore.Data;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services;

public sealed class PrintRequestSubmission
{
    private readonly ApplicationDbContext _db;
    private readonly PrivateUploadStore _uploads;

    public PrintRequestSubmission(ApplicationDbContext db, IWebHostEnvironment environment, IConfiguration configuration)
    {
        _db = db;
        _uploads = new PrivateUploadStore(environment, configuration);
    }

    public async Task<PrintRequest> SaveAsync(PrintRequestInput input, CancellationToken cancellationToken)
    {
        if (input.ModelFile is { Length: > 0 } && !input.FilePermissionConfirmed)
            throw new InvalidDataException("You must confirm that I have permission to print this file.");
        string? model = null;
        string? image = null;
        try
        {
            if (input.ModelFile is { Length: >= 0 })
                model = await _uploads.SaveAsync(input.ModelFile!, false, cancellationToken);
            if (input.ReferenceImage is { Length: >= 0 })
                image = await _uploads.SaveAsync(input.ReferenceImage, true, cancellationToken);
            var submittedAt = DateTime.UtcNow;
            var request = new PrintRequest
            {
                CustomerName = input.CustomerName.Trim(),
                CustomerEmail = input.CustomerEmail.Trim(),
                ProjectDescription = input.ProjectDescription.Trim(),
                RequestedColorsCount = input.RequestedColorsCount,
                DimensionX = input.DimensionX,
                DimensionY = input.DimensionY,
                DimensionZ = input.DimensionZ,
                MaterialType = "PLA",
                FilePath = model,
                ReferenceImagePath = image,
                PremiumCacheDrop = input.PremiumCacheDrop,
                SponsorName = input.PremiumCacheDrop ? input.SponsorName?.Trim() : null,
                SocialHandle = input.PremiumCacheDrop ? input.SocialHandle?.Trim() : null,
                SponsorMessage = input.PremiumCacheDrop ? input.SponsorMessage?.Trim() : null,
                FilePermissionConfirmed = input.FilePermissionConfirmed,
                FilePermissionConfirmedAtUtc = input.FilePermissionConfirmed ? submittedAt : null,
                Status = QuoteStatus.PendingReview,
                SubmittedAt = submittedAt
            };
            _db.PrintRequests.Add(request);
            await _db.SaveChangesAsync(cancellationToken);
            return request;
        }
        catch
        {
            _uploads.Delete(model);
            _uploads.Delete(image);
            throw;
        }
    }
}


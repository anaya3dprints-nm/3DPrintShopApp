using System.ComponentModel.DataAnnotations;

namespace ThreeDPrintStore.Models;

public class PrintRequestInput : IValidatableObject
{
    [Required, StringLength(100)]
    public string CustomerName { get; set; } = "";

    [Required, EmailAddress, StringLength(150)]
    public string CustomerEmail { get; set; } = "";

    [Required, StringLength(4000)]
    public string ProjectDescription { get; set; } = "";

    [Range(1, 4)]
    public int RequestedColorsCount { get; set; } = 1;
    
    [Required, Range(0.1, 256, ErrorMessage = "Length cannot exceed 256mm")]
    public decimal? DimensionX { get; set; }

    [Required, Range(0.1, 256, ErrorMessage = "Width cannot exceed 256mm")]
    public decimal? DimensionY { get; set; }

    [Required, Range(0.1, 256, ErrorMessage = "Height cannot exceed 256mm")]
    public decimal? DimensionZ { get; set; }
    
    public bool PremiumCacheDrop { get; set; }
    [StringLength(100)]
    public string? SponsorName { get; set; }
    [StringLength(100)]
    public string? SocialHandle { get; set; }
    [StringLength(500)]
    public string? SponsorMessage { get; set; }
    
    public IFormFile? ModelFile { get; set; }

    public IFormFile? ReferenceImage { get; set; }

    public bool FilePermissionConfirmed { get; set; }

   public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
{
    if (ModelFile?.Length > 0 && !FilePermissionConfirmed)
    {
        yield return new ValidationResult(
            "You must confirm that you have permission have this file is printed.",
            new[] { nameof(FilePermissionConfirmed) });
    }
}
}


using ThreeDPrintStore.Models; // Or wherever QuoteStatus is defined
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;


namespace ThreeDPrintStore.Models
{
	
	public class PrintRequest
	{
		[Key]
		public int Id { get; set; }
		
		[Required]
		[MaxLength(100)]
		public string CustomerName { get; set; } = string.Empty;
		
		[Required]
		[MaxLength(150)]
		public string CustomerEmail { get; set; } = string.Empty;
		[Required]
	
		public string? ProjectDescription { get; set; }
		
		public string? FilePath { get; set; } = string.Empty;
		
		public string MaterialType { get; set; } = "PLA";
		
		public int RequestedColorsCount { get; set; } = 1;

		public decimal? DimensionX { get; set; }
		public decimal? DimensionY { get; set; }
		public decimal? DimensionZ { get; set; }
		
		public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
		
		public QuoteStatus Status { get; set; } = QuoteStatus.PendingReview;
		
		public PrintQuote? Quote { get; set; }
		public string? ReferenceImagePath { get; set; }

		[NotMapped]
		public IFormFile? ReferenceImage { get; set; }
		public bool PremiumCacheDrop { get; set; }
		[MaxLength(100)] public string? SponsorName { get; set; }
		[MaxLength(100)] public string? SocialHandle { get; set; }
		[MaxLength(500)] public string? SponsorMessage { get; set; }
		public bool FilePermissionConfirmed { get; set; }
		public bool IHavePrintPermission { get; set; }
		public DateTime? FilePermissionConfirmedAtUtc { get; set; }
	}
}

using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    public class CreateDataCategoryDto
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Sensitivity { get; set; } = "Low"; // Low, Medium, High, Critical
    }

    public class CreateDataProcessorDto
    {
        [Required]
        public string Code { get; set; } = string.Empty;

        [Required]
        public string LegalName { get; set; } = string.Empty;

        public string Relationship { get; set; } = "Processor";
        public string Country { get; set; } = "IN";
        public bool DataLeavesIndia { get; set; }


        [MaxLength(500)]
        public string? WebhookUrl { get; set; }

        [MaxLength(500)]
        public string? WebhookSecret { get; set; }

        public bool IsWebhookActive { get; set; } = false;

        [Range(3, 60)]
        public int TimeoutSeconds { get; set; } = 10;
    }
}
using System;

namespace PrivacyGuard.Models
{
    // Data Categories
    public class DataCategory
    {
        public Guid DataCategoryId { get; set; }
        public Guid OrganizationId { get; set; }
        public string Category { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public string Sensitivity { get; set; } = "Low";
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
    }
}
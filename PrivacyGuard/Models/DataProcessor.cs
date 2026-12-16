using System;

namespace PrivacyGuard.Models
{
    //  Data Processors (Third Party)
    public class DataProcessor
    {
        public Guid DataProcessorId { get; set; }
        public Guid OrganizationId { get; set; }
        public string Processor { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public string Relationship { get; set; } = "Processor";
        public string Location { get; set; } = "IN";
        public string LegalName { get; set; } = string.Empty;
        public string Country { get; set; } = "IN";
        public bool DataLeavesIndia { get; set; }
    }
}

using System;

namespace PrivacyGuard.Models
{
    public class ConsentPurposeDataProcessor
    {
        public Guid ConsentPurposeId { get; set; }
        public ConsentPurpose ConsentPurpose { get; set; }
        public Guid DataProcessorId { get; set; }
        public DataProcessor DataProcessor { get; set; }
    }
}

using System;

namespace PrivacyGuard.Models
{
    // Mapping Tables (Many-to-Many join tables)
    public class ConsentPurposeDataCategory
    {
        public Guid ConsentPurposeId { get; set; }
        public ConsentPurpose ConsentPurpose { get; set; }
        public Guid DataCategoryId { get; set; }
        public DataCategory DataCategory { get; set; }
    }
}

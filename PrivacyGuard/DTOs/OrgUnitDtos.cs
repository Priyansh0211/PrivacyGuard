using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    public class OrgUnitResponseDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;

        // Naye changes (Service se match karne ke liye)
        public string UnitType { get; set; } = string.Empty;
        public Guid OrganizationId { get; set; }
        public Guid? ParentId { get; set; }

        public string UnitCode { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public int PrincipalsCount { get; set; }
        public int StaffCount { get; set; }        // is unit + saari child units ka active staff
        public int DataPrincipalCount { get; set; } // is unit + saari child units ke data principals
        public List<OrgUnitResponseDto> Children { get; set; } = new();
    }

    public class CreateOrgUnitDto
    {
        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(50)]
        public string UnitType { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string UnitCode { get; set; } = string.Empty;

        public Guid? ParentId { get; set; }

    }
    public class UpdateOrgUnitDto
    {
        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string UnitCode { get; set; } = string.Empty;
    }
}
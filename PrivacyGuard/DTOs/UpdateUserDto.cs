using System;
using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    public class UpdateUserDto
    {
        [Required(ErrorMessage = "Full name is required.")]
        [MaxLength(150)]
        public string FullName { get; set; } = string.Empty;

        [MaxLength(20, ErrorMessage = "Phone number cannot exceed 20 characters.")]
        [RegularExpression(@"^$|^(?:(?:\+91[\-\s]?|91[\-\s]?|0)?[6-9]\d{9}|\+[1-9]\d{6,14})$",
    ErrorMessage = "Enter a valid Indian mobile number or international number with country code (e.g., +919876543210).")]
        public string? PhoneNumber { get; set; }

        [Required(ErrorMessage = "Role is required.")]
        public Guid RoleId { get; set; }

        public Guid? OrgUnitId { get; set; }

        public bool IsActive { get; set; } = true;
    }
}
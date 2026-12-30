
using System;
using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    // 1. Create Training Course
    public class CreateTrainingCourseDto
    {
        [Required]
        [StringLength(200, MinimumLength = 3)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [StringLength(100, MinimumLength = 2)]
        public string Topic { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Description { get; set; }

        public string? ContentBody { get; set; }

        [MaxLength(500)]
        public string? ContentUrl { get; set; }

        [Required]
        [MaxLength(30)]
        public string Version { get; set; } = "1.0";

        // AllEmployees, Role, Department
        [Required]
        [MaxLength(30)]
        public string TargetAudience { get; set; } = "AllEmployees";

        public Guid? TargetRoleId { get; set; }

        [MaxLength(100)]
        public string? TargetDepartment { get; set; }

        public bool IsMandatory { get; set; } = true;

        [Range(1, 365)]
        public int DefaultDueDays { get; set; } = 30;
    }


    // 2. Update Training Course
    public class UpdateTrainingCourseDto
    {
        [Required]
        [StringLength(200, MinimumLength = 3)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [StringLength(100, MinimumLength = 2)]
        public string Topic { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Description { get; set; }

        public string? ContentBody { get; set; }

        [MaxLength(500)]
        public string? ContentUrl { get; set; }

        [Required]
        [MaxLength(30)]
        public string Version { get; set; } = "1.0";

        [Required]
        [MaxLength(30)]
        public string TargetAudience { get; set; } = "AllEmployees";

        public Guid? TargetRoleId { get; set; }

        [MaxLength(100)]
        public string? TargetDepartment { get; set; }

        public bool IsMandatory { get; set; }

        [Range(1, 365)]
        public int DefaultDueDays { get; set; } = 30;
    }


    // 3. Training Course Response
    public class TrainingCourseResponseDto
    {
        public Guid TrainingCourseId { get; set; }

        public string Title { get; set; } = string.Empty;

        public string Topic { get; set; } = string.Empty;

        public string? Description { get; set; }

        public string? ContentBody { get; set; }

        public string? ContentUrl { get; set; }

        public string Version { get; set; } = string.Empty;

        public string TargetAudience { get; set; } = string.Empty;

        public Guid? TargetRoleId { get; set; }

        public string? TargetDepartment { get; set; }

        public bool IsMandatory { get; set; }

        public int DefaultDueDays { get; set; }

        public string Status { get; set; } = string.Empty;

        public Guid CreatedByUserId { get; set; }

        public DateTime? PublishedAtUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; }

        public DateTime UpdatedAtUtc { get; set; }
    }
}

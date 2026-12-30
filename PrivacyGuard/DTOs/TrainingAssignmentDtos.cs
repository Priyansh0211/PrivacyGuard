
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    // 1. Request DTO
    public class AssignTrainingCourseDto
    {
        // Optional: Admin can provide a custom due date.
        // If null, course DefaultDueDays will be used.
        public DateTime? DueDateUtc { get; set; }
    }

    // 2. Individual Employee Assignment Response
    public class TrainingAssignmentItemDto
    {
        public Guid TrainingAssignmentId { get; set; }

        public Guid AssignedUserId { get; set; }

        public string EmployeeName { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public DateTime AssignedAtUtc { get; set; }

        public DateTime DueDateUtc { get; set; }

        public string Status { get; set; } = string.Empty;
    }

    // 3. Bulk Assignment Response
    public class TrainingAssignmentResultDto
    {
        public Guid TrainingCourseId { get; set; }

        public string CourseTitle { get; set; } = string.Empty;

        public int TotalEligibleEmployees { get; set; }

        public int NewlyAssignedCount { get; set; }

        public int AlreadyAssignedCount { get; set; }

        public DateTime DueDateUtc { get; set; }

        public List<TrainingAssignmentItemDto> Assignments { get; set; }
            = new List<TrainingAssignmentItemDto>();
    }
}

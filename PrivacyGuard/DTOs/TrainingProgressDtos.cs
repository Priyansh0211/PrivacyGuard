
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    // 1. Employee Progress Update Request
    public class UpdateTrainingProgressDto
    {
        [Range(1, 99)]
        public int ProgressPercentage { get; set; }
    }
    // 2. Training Progress Response
    public class TrainingProgressResponseDto
    {
        public Guid TrainingAssignmentId { get; set; }

        public Guid TrainingCourseId { get; set; }

        public string CourseTitle { get; set; } = string.Empty;

        public int ProgressPercentage { get; set; }

        public string Status { get; set; } = string.Empty;

        public DateTime DueDateUtc { get; set; }

        public DateTime? StartedAtUtc { get; set; }

        public DateTime? LastActivityAtUtc { get; set; }

        public DateTime? CompletedAtUtc { get; set; }
    }
     // 3. Employee's My Training Assignments
    public class MyTrainingAssignmentDto
    {
        public Guid TrainingAssignmentId { get; set; }

        public Guid TrainingCourseId { get; set; }

        public string CourseTitle { get; set; } = string.Empty;

        public string Topic { get; set; } = string.Empty;

        public string? Description { get; set; }

        public DateTime AssignedAtUtc { get; set; }

        public DateTime DueDateUtc { get; set; }

        public string Status { get; set; } = string.Empty;

        public int ProgressPercentage { get; set; }

        public DateTime? StartedAtUtc { get; set; }

        public DateTime? CompletedAtUtc { get; set; }

        public bool IsMandatory { get; set; }
    }
}

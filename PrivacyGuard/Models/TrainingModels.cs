using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    public class TrainingCourse
    {
        [Key]
        public Guid TrainingCourseId { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required, MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string Topic { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Description { get; set; }

        public string? ContentBody { get; set; }

        [MaxLength(500)]
        public string? ContentUrl { get; set; }

        [Required, MaxLength(30)]
        public string Version { get; set; } = "1.0";

        [Required, MaxLength(30)]
        public string TargetAudience { get; set; } = "AllEmployees";

        public Guid? TargetRoleId { get; set; }

        [ForeignKey(nameof(TargetRoleId))]
        public Role? TargetRole { get; set; }

        [MaxLength(100)]
        public string? TargetDepartment { get; set; }

        public bool IsMandatory { get; set; } = true;

        [Range(1, 365)]
        public int DefaultDueDays { get; set; } = 30;

        [Required, MaxLength(30)]
        public string Status { get; set; } = "Draft";

        public Guid CreatedByUserId { get; set; }

        [ForeignKey(nameof(CreatedByUserId))]
        public User? CreatedByUser { get; set; }

        public DateTime? PublishedAtUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<TrainingAssignment> Assignments { get; set; }
            = new List<TrainingAssignment>();

        public ICollection<TrainingQuiz> Quizzes { get; set; }
            = new List<TrainingQuiz>();
    }

    public class TrainingAssignment
    {
        [Key]
        public Guid TrainingAssignmentId { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid TrainingCourseId { get; set; }

        [ForeignKey(nameof(TrainingCourseId))]
        public TrainingCourse? TrainingCourse { get; set; }

        public Guid AssignedUserId { get; set; }

        [ForeignKey(nameof(AssignedUserId))]
        public User? AssignedUser { get; set; }

        public Guid AssignedByUserId { get; set; }

        [ForeignKey(nameof(AssignedByUserId))]
        public User? AssignedByUser { get; set; }

        public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime DueDateUtc { get; set; }

        [Required, MaxLength(30)]
        public string Status { get; set; } = "Assigned";

        public DateTime? CompletedAtUtc { get; set; }

        public TrainingProgress? Progress { get; set; }
    }

    public class TrainingProgress
    {
        [Key]
        public Guid TrainingProgressId { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid TrainingAssignmentId { get; set; }

        [ForeignKey(nameof(TrainingAssignmentId))]
        public TrainingAssignment? TrainingAssignment { get; set; }

        [Range(0, 100)]
        public int ProgressPercentage { get; set; } = 0;

        public DateTime? StartedAtUtc { get; set; }

        public DateTime? LastActivityAtUtc { get; set; }

        public DateTime? CompletedAtUtc { get; set; }
    }

    public class TrainingQuiz
    {
        [Key]
        public Guid TrainingQuizId { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid TrainingCourseId { get; set; }

        [ForeignKey(nameof(TrainingCourseId))]
        public TrainingCourse? TrainingCourse { get; set; }

        [Required, MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        public string QuestionsJson { get; set; } = "[]";

        [Range(1, 100)]
        public int PassingScore { get; set; } = 70;

        [Range(1, 20)]
        public int MaxAttempts { get; set; } = 3;

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<TrainingAttempt> Attempts { get; set; }
            = new List<TrainingAttempt>();
    }

    public class TrainingAttempt
    {
        [Key]
        public Guid TrainingAttemptId { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid TrainingQuizId { get; set; }

        [ForeignKey(nameof(TrainingQuizId))]
        public TrainingQuiz? TrainingQuiz { get; set; }

        public Guid TrainingAssignmentId { get; set; }

        [ForeignKey(nameof(TrainingAssignmentId))]
        public TrainingAssignment? TrainingAssignment { get; set; }

        public Guid UserId { get; set; }

        [ForeignKey(nameof(UserId))]
        public User? User { get; set; }

        public int AttemptNumber { get; set; } = 1;

        public string AnswersJson { get; set; } = "[]";

        public int Score { get; set; }

        public bool IsPassed { get; set; }

        public DateTime AttemptedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class TrainingCertificate
    {
        [Key]
        public Guid TrainingCertificateId { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid TrainingAssignmentId { get; set; }

        [ForeignKey(nameof(TrainingAssignmentId))]
        public TrainingAssignment? TrainingAssignment { get; set; }

        public Guid TrainingCourseId { get; set; }

        [ForeignKey(nameof(TrainingCourseId))]
        public TrainingCourse? TrainingCourse { get; set; }

        public Guid UserId { get; set; }

        [ForeignKey(nameof(UserId))]
        public User? User { get; set; }

        [Required, MaxLength(100)]
        public string CertificateNumber { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string VerificationCode { get; set; } = string.Empty;

        public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? ExpiresAtUtc { get; set; }

        [Required, MaxLength(30)]
        public string Status { get; set; } = "Active";

        [MaxLength(500)]
        public string? CertificateUrl { get; set; }
    }
}
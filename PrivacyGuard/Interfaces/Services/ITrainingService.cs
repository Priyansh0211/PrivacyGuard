
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface ITrainingService
    {
        Task<TrainingCourseResponseDto> CreateCourseAsync(
            CreateTrainingCourseDto request,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default);

        Task<TrainingCourseResponseDto?> GetCourseByIdAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default);

        Task<List<TrainingCourseResponseDto>> GetAllCoursesAsync(
            Guid organizationId,
            string? search,
            string? status,
            CancellationToken ct = default);

        Task<TrainingCourseResponseDto?> UpdateCourseAsync(
            Guid courseId,
            UpdateTrainingCourseDto request,
            Guid organizationId,
            CancellationToken ct = default);

        Task<TrainingCourseResponseDto?> PublishCourseAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default);

        // TRAINING ASSIGNMENT MANAGEMENT
        Task<TrainingAssignmentResultDto> AssignCourseAsync(
            Guid courseId,
            AssignTrainingCourseDto request,
            Guid organizationId,
            Guid assignedByUserId,
            CancellationToken ct = default);
        Task<List<TrainingAssignmentItemDto>?> GetCourseAssignmentsAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default);

        // =====================================
        // TRAINING PROGRESS MANAGEMENT
        // =====================================

        // 1. Start Training
        Task<TrainingProgressResponseDto?> StartTrainingAsync(
            Guid assignmentId,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default);

        // 2. Update Training Progress
        Task<TrainingProgressResponseDto?> UpdateProgressAsync(
            Guid assignmentId,
            UpdateTrainingProgressDto request,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default);

        // 3. Complete Training
        Task<TrainingProgressResponseDto?> CompleteTrainingAsync(
            Guid assignmentId,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default);

        // 4. Get My Training Assignments
        Task<List<MyTrainingAssignmentDto>> GetMyAssignmentsAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default);
    }
}

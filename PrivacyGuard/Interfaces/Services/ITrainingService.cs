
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
    }
}

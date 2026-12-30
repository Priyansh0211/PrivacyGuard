using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface ITrainingRepository
    {
        Task<TrainingCourse?> GetCourseByIdAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default);

        Task<List<TrainingCourse>> GetAllCoursesAsync(
            Guid organizationId,
            string? search,
            string? status,
            CancellationToken ct = default);

        Task<bool> RoleExistsAsync(
            Guid roleId,
            Guid organizationId,
            CancellationToken ct = default);

        Task AddCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default);

        Task UpdateCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default);

        Task SaveChangesAsync(
            CancellationToken ct = default);
        Task<bool> CourseVersionExistsAsync(
            Guid organizationId,
            string title,
            string version,
            Guid? excludeCourseId = null,
            CancellationToken ct = default);
    }
}

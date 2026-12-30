
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class TrainingRepository : ITrainingRepository
    {
        private readonly ApplicationDbContext _context;
        public TrainingRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        // 1. Get Training Course By ID
        public async Task<TrainingCourse?> GetCourseByIdAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default)
        {
            return await _context.TrainingCourses
                .FirstOrDefaultAsync(
                    c => c.TrainingCourseId == courseId &&
                         c.OrganizationId == organizationId,
                    ct);
        }

        // 2. Get All Training Courses
        public async Task<List<TrainingCourse>> GetAllCoursesAsync(
            Guid organizationId,
            string? search,
            string? status,
            CancellationToken ct = default)
        {
            var query = _context.TrainingCourses
                .AsNoTracking()
                .Where(c => c.OrganizationId == organizationId);

            // Search by title or topic
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();

                query = query.Where(c =>
                    c.Title.Contains(term) ||
                    c.Topic.Contains(term));
            }

            // Filter by status
            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalizedStatus = status.Trim();

                query = query.Where(c =>
                    c.Status == normalizedStatus);
            }
            return await query
                .OrderByDescending(c => c.CreatedAtUtc)
                .ToListAsync(ct);
        }
        // 3. Check Role Exists
        public async Task<bool> RoleExistsAsync(
            Guid roleId,
            Guid organizationId,
            CancellationToken ct = default)
        {
            return await _context.Roles
                .AnyAsync(r =>
                    r.Id == roleId &&
                    r.OrganizationId == organizationId,
                    ct);
        }
        public async Task<bool> CourseVersionExistsAsync(
            Guid organizationId,
            string title,
            string version,
            Guid? excludeCourseId = null,
            CancellationToken ct = default)
        {
            var query = _context.TrainingCourses.Where(c =>
                c.OrganizationId == organizationId &&
                c.Title == title &&
                c.Version == version);

            if (excludeCourseId.HasValue)
            {
                query = query.Where(c =>
                    c.TrainingCourseId != excludeCourseId.Value);
            }

            return await query.AnyAsync(ct);
        }
        // 4. Add Training Course
        public async Task AddCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default)
        {
            await _context.TrainingCourses.AddAsync(course, ct);
        }
        // 5. Update Training Course
        public async Task UpdateCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default)
        {
            _context.TrainingCourses.Update(course);

            await Task.CompletedTask;
        }
        // 6. Save Changes
        public async Task SaveChangesAsync(
            CancellationToken ct = default)
        {
            await _context.SaveChangesAsync(ct);
        }
    }
}

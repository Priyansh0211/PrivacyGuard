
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

        // ==========================================
        // COURSE MANAGEMENT
        // ==========================================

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

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();

                query = query.Where(c =>
                    c.Title.Contains(term) ||
                    c.Topic.Contains(term));
            }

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

        // 4. Check Duplicate Course Version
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

        // 5. Add Training Course
        public async Task AddCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default)
        {
            await _context.TrainingCourses.AddAsync(course, ct);
        }

        // 6. Update Training Course
        public async Task UpdateCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default)
        {
            _context.TrainingCourses.Update(course);

            await Task.CompletedTask;
        }


        // ==========================================
        // TRAINING ASSIGNMENT MANAGEMENT
        // ==========================================
        public async Task<bool> UserExistsInOrganizationAsync(
            Guid userId,
            Guid organizationId,
            CancellationToken ct = default)
        {
            return await _context.Users.AnyAsync(u =>
                u.UserId == userId &&
                u.OrganizationId == organizationId &&
                u.IsActive,
                ct);
        }
        // 7. Get Eligible Employees
        public async Task<List<User>> GetEligibleEmployeesAsync(
            TrainingCourse course,
            Guid organizationId,
            CancellationToken ct = default)
        {
            if (organizationId == Guid.Empty ||
                course.OrganizationId != organizationId)
            {
                return new List<User>();
            }

            // Only active employees of the same organization
            var query = _context.Users
                .AsNoTracking()
                .Where(u =>
                    u.OrganizationId == organizationId &&
                    u.IsActive);

            // Exclude DataPrincipal role accounts
            query = query.Where(u =>
                !_context.Roles.Any(r =>
                    r.Id == u.RoleId &&
                    r.OrganizationId == organizationId &&
                    r.Name == "DataPrincipal"));

            // Apply Target Audience filter
            switch (course.TargetAudience.Trim().ToLowerInvariant())
            {
                case "allemployees":
                    // All active employees
                    break;

                case "role":

                    if (!course.TargetRoleId.HasValue)
                        return new List<User>();

                    query = query.Where(u =>
                        u.RoleId == course.TargetRoleId.Value);

                    break;

                case "department":

                    if (string.IsNullOrWhiteSpace(
                        course.TargetDepartment))
                    {
                        return new List<User>();
                    }

                    string department =
                        course.TargetDepartment.Trim();

                    query = query.Where(u =>
                        u.Department != null &&
                        u.Department == department);

                    break;

                default:
                    return new List<User>();
            }

            return await query
                .OrderBy(u => u.FullName)
                .ToListAsync(ct);
        }


        // 8. Get Existing Assigned User IDs
        public async Task<HashSet<Guid>>
            GetExistingAssignedUserIdsAsync(
                Guid courseId,
                Guid organizationId,
                CancellationToken ct = default)
        {
            var existingIds = await _context.TrainingAssignments
                .AsNoTracking()
                .Where(a =>
                    a.TrainingCourseId == courseId &&
                    a.OrganizationId == organizationId)
                .Select(a => a.AssignedUserId)
                .ToListAsync(ct);

            return existingIds.ToHashSet();
        }


        // 9. Add Multiple Training Assignments
        public async Task AddAssignmentsAsync(
            List<TrainingAssignment> assignments,
            CancellationToken ct = default)
        {
            if (assignments == null || assignments.Count == 0)
                return;

            await _context.TrainingAssignments.AddRangeAsync(
                assignments,
                ct);
        }
        // Get all assignments for a course
        public async Task<List<TrainingAssignment>>GetCourseAssignmentsAsync(Guid courseId,Guid organizationId,
                CancellationToken ct = default)
        {
            return await _context.TrainingAssignments
                .AsNoTracking()
                .Include(a => a.AssignedUser)
                .Where(a =>
                    a.TrainingCourseId == courseId &&
                    a.OrganizationId == organizationId)
                .OrderByDescending(a => a.AssignedAtUtc)
                .ToListAsync(ct);
        }

        // ==========================================
        // TRAINING PROGRESS - REPOSITORY METHODS
        // 1. Get Assignment for Progress Tracking
        public async Task<TrainingAssignment?> GetAssignmentForProgressAsync(
            Guid assignmentId,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default)
        {
            return await _context.TrainingAssignments
                .Include(a => a.TrainingCourse)
                .Include(a => a.Progress)
                .FirstOrDefaultAsync(a =>
                    a.TrainingAssignmentId == assignmentId &&
                    a.OrganizationId == organizationId &&
                    a.AssignedUserId == userId,
                    ct);
        }
        // 2. Get Logged-in Employee's Assignments
        public async Task<List<TrainingAssignment>> GetMyAssignmentsAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default)
        {
            return await _context.TrainingAssignments
                .Include(a => a.TrainingCourse)
                .Include(a => a.Progress)
                .Where(a =>
                    a.OrganizationId == organizationId &&
                    a.AssignedUserId == userId)
                .OrderBy(a => a.DueDateUtc)
                .ToListAsync(ct);
        }

        // 10. Save Changes
        public async Task SaveChangesAsync(
            CancellationToken ct = default)
        {
            await _context.SaveChangesAsync(ct);
        }
    }
}

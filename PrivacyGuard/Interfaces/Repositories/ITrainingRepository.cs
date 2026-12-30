
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface ITrainingRepository
    {
        // COURSE MANAGEMENT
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
        Task<bool> CourseVersionExistsAsync(
            Guid organizationId,
            string title,
            string version,
            Guid? excludeCourseId = null,
            CancellationToken ct = default);

        Task AddCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default);

        Task UpdateCourseAsync(
            TrainingCourse course,
            CancellationToken ct = default);

        // TRAINING ASSIGNMENT MANAGEMENT

        // Get eligible employees according to
        // AllEmployees / Role / Department

        Task<bool> UserExistsInOrganizationAsync(
            Guid userId,
            Guid organizationId,
            CancellationToken ct = default);

        // Get all assignments of a course
        Task<List<TrainingAssignment>> GetCourseAssignmentsAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default);
        Task<List<User>> GetEligibleEmployeesAsync(
            TrainingCourse course,
            Guid organizationId,
            CancellationToken ct = default);

        // Get one assignment for its assigned employee
        Task<TrainingAssignment?> GetAssignmentForProgressAsync(
            Guid assignmentId,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default);

        // Get all assignments for the logged-in employee
        Task<List<TrainingAssignment>> GetMyAssignmentsAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default);

        // Get already assigned employee IDs
        // to prevent duplicate assignments
        Task<HashSet<Guid>> GetExistingAssignedUserIdsAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default);

        // Add multiple employee assignments
        Task AddAssignmentsAsync(
            List<TrainingAssignment> assignments,
            CancellationToken ct = default);

        // SAVE CHANGES
        Task SaveChangesAsync(
            CancellationToken ct = default);
    }
}

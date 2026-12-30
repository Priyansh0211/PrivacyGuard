
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class TrainingService : ITrainingService
    {
        private readonly ITrainingRepository _repository;

        public TrainingService(ITrainingRepository repository)
        {
            _repository = repository;
        }

        // Normalize target audience
        private static string NormalizeAudience(string audience)
        {
            return audience.Trim().ToLowerInvariant() switch
            {
                "allemployees" => "AllEmployees",
                "role" => "Role",
                "department" => "Department",
                _ => throw new ArgumentException(
                    "Invalid target audience. Use AllEmployees, Role or Department.")
            };
        }

        // Validate target audience
        private async Task ValidateAudienceAsync(
            string audience,
            Guid? roleId,
            string? department,
            Guid organizationId,
            CancellationToken ct)
        {
            if (audience == "Role")
            {
                if (!roleId.HasValue || roleId.Value == Guid.Empty)
                    throw new ArgumentException(
                        "Target Role is required.");

                bool exists = await _repository.RoleExistsAsync(
                    roleId.Value,
                    organizationId,
                    ct);

                if (!exists)
                    throw new ArgumentException(
                        "Selected role does not exist in this organization.");
            }

            if (audience == "Department" &&
                string.IsNullOrWhiteSpace(department))
            {
                throw new ArgumentException(
                    "Target Department is required.");
            }
        }

        // 1. Create Training Course
        public async Task<TrainingCourseResponseDto> CreateCourseAsync(
            CreateTrainingCourseDto request,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default)
        {
            if (organizationId == Guid.Empty ||
                userId == Guid.Empty)
            {
                throw new ArgumentException(
                    "Invalid organization or user identity.");
            }

            string audience = NormalizeAudience(request.TargetAudience);

            await ValidateAudienceAsync(
                audience,
                request.TargetRoleId,
                request.TargetDepartment,
                organizationId,
                ct);

            string title = request.Title.Trim();
            string version = request.Version.Trim();

            bool duplicate = await _repository.CourseVersionExistsAsync(
                organizationId,
                title,
                version,
                null,
                ct);

            if (duplicate)
                throw new InvalidOperationException(
                    "A course with this title and version already exists.");

            var course = new TrainingCourse
            {
                TrainingCourseId = Guid.NewGuid(),
                OrganizationId = organizationId,

                Title = title,
                Topic = request.Topic.Trim(),
                Description = request.Description?.Trim(),

                ContentBody = request.ContentBody,
                ContentUrl = request.ContentUrl?.Trim(),

                Version = version,

                TargetAudience = audience,

                TargetRoleId = audience == "Role"
                    ? request.TargetRoleId : null,

                TargetDepartment = audience == "Department"
                    ? request.TargetDepartment?.Trim() : null,

                IsMandatory = request.IsMandatory,
                DefaultDueDays = request.DefaultDueDays,

                Status = "Draft",

                CreatedByUserId = userId,

                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            await _repository.AddCourseAsync(course, ct);

            await _repository.SaveChangesAsync(ct);

            return MapToResponse(course);
        }

        // 2. Get Training Course By ID
        public async Task<TrainingCourseResponseDto?> GetCourseByIdAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default)
        {
            var course = await _repository.GetCourseByIdAsync(
                courseId,
                organizationId,
                ct);

            if (course == null)
                return null;

            return MapToResponse(course);
        }

        // 3. Get All Training Courses
        public async Task<List<TrainingCourseResponseDto>> GetAllCoursesAsync(
            Guid organizationId,
            string? search,
            string? status,
            CancellationToken ct = default)
        {
            if (organizationId == Guid.Empty)
                throw new ArgumentException(
                    "Invalid organization.");

            var courses = await _repository.GetAllCoursesAsync(
                organizationId,
                search,
                status,
                ct);

            return courses.Select(MapToResponse).ToList();
        }

        // 4. Update Training Course
        public async Task<TrainingCourseResponseDto?> UpdateCourseAsync(
            Guid courseId,
            UpdateTrainingCourseDto request,
            Guid organizationId,
            CancellationToken ct = default)
        {
            var course = await _repository.GetCourseByIdAsync(
                courseId,
                organizationId,
                ct);

            if (course == null)
                return null;

            if (course.Status != "Draft")
                throw new InvalidOperationException(
                    "Only Draft courses can be updated.");

            string audience = NormalizeAudience(request.TargetAudience);

            await ValidateAudienceAsync(
                audience,
                request.TargetRoleId,
                request.TargetDepartment,
                organizationId,
                ct);

            string title = request.Title.Trim();
            string version = request.Version.Trim();

            bool duplicate = await _repository.CourseVersionExistsAsync(
                organizationId,
                title,
                version,
                courseId,
                ct);

            if (duplicate)
                throw new InvalidOperationException(
                    "Another course with this title and version already exists.");

            course.Title = title;
            course.Topic = request.Topic.Trim();
            course.Description = request.Description?.Trim();

            course.ContentBody = request.ContentBody;
            course.ContentUrl = request.ContentUrl?.Trim();

            course.Version = version;

            course.TargetAudience = audience;

            course.TargetRoleId = audience == "Role"
                ? request.TargetRoleId : null;

            course.TargetDepartment = audience == "Department"
                ? request.TargetDepartment?.Trim() : null;

            course.IsMandatory = request.IsMandatory;
            course.DefaultDueDays = request.DefaultDueDays;

            course.UpdatedAtUtc = DateTime.UtcNow;

            await _repository.UpdateCourseAsync(course, ct);

            await _repository.SaveChangesAsync(ct);

            return MapToResponse(course);
        }

        // 5. Publish Training Course
        public async Task<TrainingCourseResponseDto?> PublishCourseAsync(
            Guid courseId,
            Guid organizationId,
            CancellationToken ct = default)
        {
            var course = await _repository.GetCourseByIdAsync(
                courseId,
                organizationId,
                ct);

            if (course == null)
                return null;

            if (course.Status == "Published")
                return MapToResponse(course);

            if (course.Status != "Draft")
                throw new InvalidOperationException(
                    "Only Draft courses can be published.");

            if (string.IsNullOrWhiteSpace(course.ContentBody) &&
                string.IsNullOrWhiteSpace(course.ContentUrl))
            {
                throw new InvalidOperationException(
                    "Add training content or a content URL before publishing.");
            }

            course.Status = "Published";
            course.PublishedAtUtc = DateTime.UtcNow;
            course.UpdatedAtUtc = DateTime.UtcNow;

            await _repository.UpdateCourseAsync(course, ct);

            await _repository.SaveChangesAsync(ct);

            return MapToResponse(course);
        }

        // Convert Model into Response DTO
        private static TrainingCourseResponseDto MapToResponse(
            TrainingCourse course)
        {
            return new TrainingCourseResponseDto
            {
                TrainingCourseId = course.TrainingCourseId,

                Title = course.Title,
                Topic = course.Topic,
                Description = course.Description,

                ContentBody = course.ContentBody,
                ContentUrl = course.ContentUrl,

                Version = course.Version,

                TargetAudience = course.TargetAudience,
                TargetRoleId = course.TargetRoleId,
                TargetDepartment = course.TargetDepartment,

                IsMandatory = course.IsMandatory,
                DefaultDueDays = course.DefaultDueDays,

                Status = course.Status,

                CreatedByUserId = course.CreatedByUserId,

                PublishedAtUtc = course.PublishedAtUtc,

                CreatedAtUtc = course.CreatedAtUtc,
                UpdatedAtUtc = course.UpdatedAtUtc
            };
        }
    }
}

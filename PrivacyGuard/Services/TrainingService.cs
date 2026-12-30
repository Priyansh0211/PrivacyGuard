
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

        // ==========================================
        // 6. ASSIGN TRAINING COURSE TO EMPLOYEES
        // ==========================================

        public async Task<TrainingAssignmentResultDto> AssignCourseAsync(
            Guid courseId,
            AssignTrainingCourseDto request,
            Guid organizationId,
            Guid assignedByUserId,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            if (courseId == Guid.Empty ||
                organizationId == Guid.Empty ||
                assignedByUserId == Guid.Empty)
            {
                throw new ArgumentException(
                    "Invalid course, organization or user ID.");
            }

            // 1. Verify assigning user
            bool assignerExists =
                await _repository.UserExistsInOrganizationAsync(
                    assignedByUserId,
                    organizationId,
                    ct);

            if (!assignerExists)
            {
                throw new UnauthorizedAccessException(
                    "Assigning user is not an active user of this organization.");
            }

            // 2. Get course
            var course = await _repository.GetCourseByIdAsync(
                courseId,
                organizationId,
                ct);

            if (course == null)
            {
                throw new KeyNotFoundException(
                    "Training course not found.");
            }

            // 3. Only published courses can be assigned
            if (course.Status != "Published")
            {
                throw new InvalidOperationException(
                    "Only published training courses can be assigned.");
            }

            // 4. Get eligible employees
            var eligibleEmployees =
                await _repository.GetEligibleEmployeesAsync(
                    course,
                    organizationId,
                    ct);

            // 5. Calculate due date
            DateTime dueDateUtc;

            if (request.DueDateUtc.HasValue)
            {
                var suppliedDate = request.DueDateUtc.Value;

                dueDateUtc = suppliedDate.Kind switch
                {
                    DateTimeKind.Utc => suppliedDate,
                    DateTimeKind.Local => suppliedDate.ToUniversalTime(),
                    _ => DateTime.SpecifyKind(
                        suppliedDate, DateTimeKind.Utc)
                };
            }
            else
            {
                dueDateUtc = DateTime.UtcNow.AddDays(
                    course.DefaultDueDays);
            }

            if (dueDateUtc <= DateTime.UtcNow)
            {
                throw new ArgumentException(
                    "Training due date must be in the future.");
            }

            // 6. Get previously assigned employees
            var existingUserIds =
                await _repository.GetExistingAssignedUserIdsAsync(
                    courseId,
                    organizationId,
                    ct);

            // 7. Remove already assigned employees
            var newEmployees = eligibleEmployees
                .Where(u => !existingUserIds.Contains(u.UserId))
                .ToList();

            // 8. Create assignments and progress records
            DateTime assignedAtUtc = DateTime.UtcNow;

            var assignments = new List<TrainingAssignment>();

            var responseItems =
                new List<TrainingAssignmentItemDto>();

            foreach (var employee in newEmployees)
            {
                Guid assignmentId = Guid.NewGuid();

                var assignment = new TrainingAssignment
                {
                    TrainingAssignmentId = assignmentId,

                    OrganizationId = organizationId,

                    TrainingCourseId = courseId,

                    AssignedUserId = employee.UserId,

                    AssignedByUserId = assignedByUserId,

                    AssignedAtUtc = assignedAtUtc,

                    DueDateUtc = dueDateUtc,

                    Status = "Assigned",

                    // Create initial progress record
                    Progress = new TrainingProgress
                    {
                        TrainingProgressId = Guid.NewGuid(),

                        OrganizationId = organizationId,

                        TrainingAssignmentId = assignmentId,

                        ProgressPercentage = 0
                    }
                };

                assignments.Add(assignment);

                responseItems.Add(new TrainingAssignmentItemDto
                {
                    TrainingAssignmentId = assignmentId,

                    AssignedUserId = employee.UserId,

                    EmployeeName = employee.FullName,

                    Email = employee.Email,

                    AssignedAtUtc = assignedAtUtc,

                    DueDateUtc = dueDateUtc,

                    Status = "Assigned"
                });
            }

            // 9. Save new assignments
            await _repository.AddAssignmentsAsync(
                assignments,
                ct);

            await _repository.SaveChangesAsync(ct);

            // 10. Return assignment summary
            return new TrainingAssignmentResultDto
            {
                TrainingCourseId = courseId,

                CourseTitle = course.Title,

                TotalEligibleEmployees = eligibleEmployees.Count,

                NewlyAssignedCount = assignments.Count,

                AlreadyAssignedCount =
                    eligibleEmployees.Count -
                    newEmployees.Count,

                DueDateUtc = dueDateUtc,

                Assignments = responseItems
            };
        }
        // ==========================================
        // 7. GET COURSE ASSIGNMENTS
        // ==========================================

        public async Task<List<TrainingAssignmentItemDto>?>
            GetCourseAssignmentsAsync(
                Guid courseId,
                Guid organizationId,
                CancellationToken ct = default)
        {
            // Verify course belongs to organization
            var course = await _repository.GetCourseByIdAsync(
                courseId,
                organizationId,
                ct);

            if (course == null)
                return null;

            // Fetch employee assignments
            var assignments = await _repository.GetCourseAssignmentsAsync(
                courseId,
                organizationId,
                ct);

            return assignments.Select(a => new TrainingAssignmentItemDto
            {
                TrainingAssignmentId = a.TrainingAssignmentId,

                AssignedUserId = a.AssignedUserId,

                EmployeeName = a.AssignedUser?.FullName ?? string.Empty,

                Email = a.AssignedUser?.Email ?? string.Empty,

                AssignedAtUtc = a.AssignedAtUtc,

                DueDateUtc = a.DueDateUtc,

                Status = a.Status

            }).ToList();
        }

        // ==========================================
        // TRAINING PROGRESS MANAGEMENT
        // ==========================================

        // Helper: Create Progress Record if Missing
        private static TrainingProgress EnsureProgress(
            TrainingAssignment assignment,
            Guid organizationId)
        {
            if (assignment.Progress == null)
            {
                assignment.Progress = new TrainingProgress
                {
                    TrainingProgressId = Guid.NewGuid(),
                    OrganizationId = organizationId,
                    TrainingAssignmentId = assignment.TrainingAssignmentId,
                    ProgressPercentage = 0
                };
            }

            return assignment.Progress;
        }


        // Helper: Convert to Progress Response DTO
        private static TrainingProgressResponseDto MapProgressResponse(
            TrainingAssignment assignment)
        {
            return new TrainingProgressResponseDto
            {
                TrainingAssignmentId = assignment.TrainingAssignmentId,

                TrainingCourseId = assignment.TrainingCourseId,

                CourseTitle = assignment.TrainingCourse?.Title
                    ?? string.Empty,

                ProgressPercentage =
                    assignment.Progress?.ProgressPercentage ?? 0,

                Status = assignment.Status,

                DueDateUtc = assignment.DueDateUtc,

                StartedAtUtc = assignment.Progress?.StartedAtUtc,

                LastActivityAtUtc = assignment.Progress?.LastActivityAtUtc,

                CompletedAtUtc = assignment.Progress?.CompletedAtUtc
            };
        }


        // 1. START TRAINING
        public async Task<TrainingProgressResponseDto?> StartTrainingAsync(
            Guid assignmentId,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default)
        {
            var assignment =
                await _repository.GetAssignmentForProgressAsync(
                    assignmentId,
                    organizationId,
                    userId,
                    ct);

            if (assignment == null)
                return null;

            if (assignment.Status == "Completed")
                throw new InvalidOperationException(
                    "Training is already completed.");

            if (assignment.Status != "Assigned" &&
                assignment.Status != "InProgress" &&
                assignment.Status != "Overdue")
            {
                throw new InvalidOperationException(
                    "This training cannot be started in its current status.");
            }

            var progress = EnsureProgress(
                assignment,
                organizationId);

            DateTime now = DateTime.UtcNow;

            if (!progress.StartedAtUtc.HasValue)
                progress.StartedAtUtc = now;

            progress.LastActivityAtUtc = now;

            assignment.Status =
                assignment.DueDateUtc <= now
                    ? "Overdue"
                    : "InProgress";

            await _repository.SaveChangesAsync(ct);

            return MapProgressResponse(assignment);
        }


        // 2. UPDATE TRAINING PROGRESS
        public async Task<TrainingProgressResponseDto?> UpdateProgressAsync(
            Guid assignmentId,
            UpdateTrainingProgressDto request,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            if (request.ProgressPercentage < 1 ||
                request.ProgressPercentage > 99)
            {
                throw new ArgumentException(
                    "Progress must be between 1 and 99. Use Complete Training to reach 100%.");
            }

            var assignment =
                await _repository.GetAssignmentForProgressAsync(
                    assignmentId,
                    organizationId,
                    userId,
                    ct);

            if (assignment == null)
                return null;

            if (assignment.Status == "Completed")
                throw new InvalidOperationException(
                    "Completed training progress cannot be changed.");

            var progress = assignment.Progress;

            if (progress == null ||
                !progress.StartedAtUtc.HasValue)
            {
                throw new InvalidOperationException(
                    "Please start the training before updating progress.");
            }

            if (assignment.Status != "InProgress" &&
                assignment.Status != "Overdue")
            {
                throw new InvalidOperationException(
                    "Training is not in a valid progress state.");
            }

            if (request.ProgressPercentage < progress.ProgressPercentage)
            {
                throw new ArgumentException(
                    "Training progress cannot be decreased.");
            }

            DateTime now = DateTime.UtcNow;

            progress.ProgressPercentage = request.ProgressPercentage;
            progress.LastActivityAtUtc = now;

            assignment.Status =
                assignment.DueDateUtc <= now
                    ? "Overdue"
                    : "InProgress";

            await _repository.SaveChangesAsync(ct);

            return MapProgressResponse(assignment);
        }


        // 3. COMPLETE TRAINING
        public async Task<TrainingProgressResponseDto?> CompleteTrainingAsync(
            Guid assignmentId,
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default)
        {
            var assignment =
                await _repository.GetAssignmentForProgressAsync(
                    assignmentId,
                    organizationId,
                    userId,
                    ct);

            if (assignment == null)
                return null;

            if (assignment.Status == "Completed")
                return MapProgressResponse(assignment);

            var progress = assignment.Progress;

            if (progress == null ||
                !progress.StartedAtUtc.HasValue)
            {
                throw new InvalidOperationException(
                    "Please start the training before completing it.");
            }

            DateTime now = DateTime.UtcNow;

            progress.ProgressPercentage = 100;
            progress.CompletedAtUtc = now;
            progress.LastActivityAtUtc = now;

            assignment.Status = "Completed";
            assignment.CompletedAtUtc = now;

            await _repository.SaveChangesAsync(ct);

            return MapProgressResponse(assignment);
        }


        // 4. GET MY TRAINING ASSIGNMENTS
        public async Task<List<MyTrainingAssignmentDto>> GetMyAssignmentsAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken ct = default)
        {
            if (organizationId == Guid.Empty ||
                userId == Guid.Empty)
            {
                throw new ArgumentException(
                    "Invalid user or organization.");
            }

            var assignments =
                await _repository.GetMyAssignmentsAsync(
                    organizationId,
                    userId,
                    ct);

            DateTime now = DateTime.UtcNow;

            bool hasOverdueChanges = false;

            // Automatically mark pending expired assignments as Overdue
            foreach (var assignment in assignments)
            {
                if ((assignment.Status == "Assigned" ||
                     assignment.Status == "InProgress") &&
                    assignment.DueDateUtc <= now)
                {
                    assignment.Status = "Overdue";
                    hasOverdueChanges = true;
                }
            }

            if (hasOverdueChanges)
                await _repository.SaveChangesAsync(ct);

            return assignments.Select(a => new MyTrainingAssignmentDto
            {
                TrainingAssignmentId = a.TrainingAssignmentId,

                TrainingCourseId = a.TrainingCourseId,

                CourseTitle = a.TrainingCourse?.Title ?? string.Empty,

                Topic = a.TrainingCourse?.Topic ?? string.Empty,

                Description = a.TrainingCourse?.Description,

                AssignedAtUtc = a.AssignedAtUtc,

                DueDateUtc = a.DueDateUtc,

                Status = a.Status,

                ProgressPercentage =
                    a.Progress?.ProgressPercentage ?? 0,

                StartedAtUtc = a.Progress?.StartedAtUtc,

                CompletedAtUtc = a.Progress?.CompletedAtUtc,

                IsMandatory = a.TrainingCourse?.IsMandatory ?? false

            }).ToList();
        }

        // Convert Model into Response DTO
        private static TrainingCourseResponseDto MapToResponse(TrainingCourse course)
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

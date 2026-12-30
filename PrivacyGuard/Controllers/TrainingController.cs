using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using System.Security.Claims;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class TrainingController : ControllerBase
    {
        private readonly ITrainingService _trainingService;
        private readonly ILogger<TrainingController> _logger;

        public TrainingController(
            ITrainingService trainingService,
            ILogger<TrainingController> logger)
        {
            _trainingService = trainingService;
            _logger = logger;
        }

        // Get Organization and User ID from JWT
        private bool TryGetContext(
            out Guid organizationId,
            out Guid userId)
        {
            organizationId = Guid.Empty;
            userId = Guid.Empty;

            return Guid.TryParse(
                User.FindFirstValue("OrganizationId"),
                out organizationId)
                && organizationId != Guid.Empty
                && Guid.TryParse(
                    User.FindFirstValue(ClaimTypes.NameIdentifier),
                    out userId)
                && userId != Guid.Empty;
        }


        // ==========================================
        // 1. GET ALL TRAINING COURSES
        // GET: api/Training/getall
        // ==========================================

        [HttpGet("getall")]
        [HasPermission("Training.View")]

        public async Task<IActionResult> GetAll(
            [FromQuery] string? search = null,
            [FromQuery] string? status = null,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var courses = await _trainingService.GetAllCoursesAsync(
                    orgId,
                    search,
                    status,
                    ct);

                return Ok(new
                {
                    message = "Training courses retrieved successfully.",
                    totalCount = courses.Count,
                    data = courses
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving training courses.");

                return StatusCode(500, new
                {
                    message = "An error occurred while retrieving training courses.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "GetAll training request completed. TraceId: {TraceId}",
                    HttpContext.TraceIdentifier);
            }
        }
        // 2. GET TRAINING COURSE BY ID
        // GET: api/Training/getbyid/{id}

        [HttpGet("getbyid/{id:guid}")]
        [HasPermission("Training.View")]

        public async Task<IActionResult> GetById(
            Guid id,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var course = await _trainingService.GetCourseByIdAsync(
                    id,
                    orgId,
                    ct);

                if (course == null)
                    return NotFound(new
                    {
                        message = "Training course not found."
                    });

                return Ok(new
                {
                    message = "Training course retrieved successfully.",
                    data = course
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error retrieving training course {CourseId}.", id);

                return StatusCode(500, new
                {
                    message = "An error occurred while retrieving the training course.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "GetById training request completed. CourseId: {CourseId}",
                    id);
            }
        }
        // 3. CREATE TRAINING COURSE
        // POST: api/Training/create

        [HttpPost("create")]
        [HasPermission("Training.Manage")]

        public async Task<IActionResult> Create(
            [FromBody] CreateTrainingCourseDto request,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var result = await _trainingService.CreateCourseAsync(
                    request,
                    orgId,
                    userId,
                    ct);

                return CreatedAtAction(
                    nameof(GetById),
                    new { id = result.TrainingCourseId },
                    new
                    {
                        message = "Training course created successfully.",
                        data = result
                    });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Database error creating training course.");

                return Conflict(new
                {
                    message = "The course could not be saved. Check for duplicate course details."
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating training course.");

                return StatusCode(500, new
                {
                    message = "An error occurred while creating the training course.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "Create training request completed. TraceId: {TraceId}",
                    HttpContext.TraceIdentifier);
            }
        }
        // 4. UPDATE TRAINING COURSE
        // PUT: api/Training/update/{id}

        [HttpPut("update/{id:guid}")]
        [HasPermission("Training.Manage")]

        public async Task<IActionResult> Update(
            Guid id,
            [FromBody] UpdateTrainingCourseDto request,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var result = await _trainingService.UpdateCourseAsync(
                    id,
                    request,
                    orgId,
                    ct);

                if (result == null)
                    return NotFound(new
                    {
                        message = "Training course not found."
                    });

                return Ok(new
                {
                    message = "Training course updated successfully.",
                    data = result
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex,
                    "Database error updating training course {CourseId}.", id);

                return Conflict(new
                {
                    message = "The course update conflicts with existing database records."
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error updating training course {CourseId}.", id);

                return StatusCode(500, new
                {
                    message = "An error occurred while updating the training course.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "Update training request completed. CourseId: {CourseId}",
                    id);
            }
        }
        // 5. PUBLISH TRAINING COURSE
        // POST: api/Training/publish/{id}

        [HttpPost("publish/{id:guid}")]
        [HasPermission("Training.Manage")]
        public async Task<IActionResult> Publish(
            Guid id,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var result = await _trainingService.PublishCourseAsync(
                    id,
                    orgId,
                    ct);

                if (result == null)
                    return NotFound(new
                    {
                        message = "Training course not found."
                    });

                return Ok(new
                {
                    message = "Training course published successfully.",
                    data = result
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error publishing training course {CourseId}.", id);

                return StatusCode(500, new
                {
                    message = "An error occurred while publishing the training course.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "Publish training request completed. CourseId: {CourseId}",
                    id);
            }
        }
        // 6. ASSIGN TRAINING COURSE
        // POST: api/Training/assign/{courseId}

        [HttpPost("assign/{courseId:guid}")]
        [HasPermission("Training.Manage")]

        public async Task<IActionResult> AssignCourse(
            Guid courseId,
            [FromBody] AssignTrainingCourseDto request,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var result = await _trainingService.AssignCourseAsync(
                    courseId,
                    request,
                    orgId,
                    userId,
                    ct);

                return Ok(new
                {
                    message = "Training course assigned successfully.",
                    data = result
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(403, new { message = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex,
                    "Database error assigning training course {CourseId}.", courseId);

                return Conflict(new
                {
                    message = "Assignment could not be saved. Check for duplicate assignments."
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error assigning training course {CourseId}.", courseId);

                return StatusCode(500, new
                {
                    message = "An error occurred while assigning training.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "AssignCourse request completed. CourseId: {CourseId}",
                    courseId);
            }
        }

        // 7. GET COURSE ASSIGNMENTS
        // GET: api/Training/assignments/{courseId}

        [HttpGet("assignments/{courseId:guid}")]
        [HasPermission("Training.View")]

        public async Task<IActionResult> GetCourseAssignments(Guid courseId,CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var assignments =
                    await _trainingService.GetCourseAssignmentsAsync(
                        courseId,
                        orgId,
                        ct);

                if (assignments == null)
                    return NotFound(new
                    {
                        message = "Training course not found."
                    });

                return Ok(new
                {
                    message = "Course assignments retrieved successfully.",
                    totalCount = assignments.Count,
                    data = assignments
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error retrieving assignments for course {CourseId}.",
                    courseId);

                return StatusCode(500, new
                {
                    message = "An error occurred while retrieving course assignments.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "GetCourseAssignments request completed. CourseId: {CourseId}",
                    courseId);
            }
        }

        // ==========================================
        // 8. START TRAINING
        // POST: api/Training/start/{assignmentId}
        // ==========================================

        [HttpPost("start/{assignmentId:guid}")]

        public async Task<IActionResult> StartTraining(
            Guid assignmentId,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var result = await _trainingService.StartTrainingAsync(
                    assignmentId,
                    orgId,
                    userId,
                    ct);

                if (result == null)
                    return NotFound(new
                    {
                        message = "Training assignment not found."
                    });

                return Ok(new
                {
                    message = "Training started successfully.",
                    data = result
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error starting training assignment {AssignmentId}.",
                    assignmentId);

                return StatusCode(500, new
                {
                    message = "An error occurred while starting training.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "StartTraining request completed. AssignmentId: {AssignmentId}",
                    assignmentId);
            }
        }


        // ==========================================
        // 9. UPDATE TRAINING PROGRESS
        // PUT: api/Training/progress/{assignmentId}
        // ==========================================

        [HttpPut("progress/{assignmentId:guid}")]

        public async Task<IActionResult> UpdateProgress(
            Guid assignmentId,
            [FromBody] UpdateTrainingProgressDto request,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var result = await _trainingService.UpdateProgressAsync(
                    assignmentId,
                    request,
                    orgId,
                    userId,
                    ct);

                if (result == null)
                    return NotFound(new
                    {
                        message = "Training assignment not found."
                    });

                return Ok(new
                {
                    message = "Training progress updated successfully.",
                    data = result
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error updating training progress {AssignmentId}.",
                    assignmentId);

                return StatusCode(500, new
                {
                    message = "An error occurred while updating training progress.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "UpdateProgress request completed. AssignmentId: {AssignmentId}",
                    assignmentId);
            }
        }


        // ==========================================
        // 10. COMPLETE TRAINING
        // POST: api/Training/complete/{assignmentId}
        // ==========================================

        [HttpPost("complete/{assignmentId:guid}")]

        public async Task<IActionResult> CompleteTraining(
            Guid assignmentId,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var result = await _trainingService.CompleteTrainingAsync(
                    assignmentId,
                    orgId,
                    userId,
                    ct);

                if (result == null)
                    return NotFound(new
                    {
                        message = "Training assignment not found."
                    });

                return Ok(new
                {
                    message = "Training completed successfully.",
                    data = result
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error completing training assignment {AssignmentId}.",
                    assignmentId);

                return StatusCode(500, new
                {
                    message = "An error occurred while completing training.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "CompleteTraining request completed. AssignmentId: {AssignmentId}",
                    assignmentId);
            }
        }


        // ==========================================
        // 11. GET MY TRAINING ASSIGNMENTS
        // GET: api/Training/my-assignments

        [HttpGet("my-assignments")]
        public async Task<IActionResult> GetMyAssignments(
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return Unauthorized(new
                    {
                        message = "Organization or user context missing."
                    });

                var assignments =
                    await _trainingService.GetMyAssignmentsAsync(
                        orgId,
                        userId,
                        ct);

                return Ok(new
                {
                    message = "Your training assignments retrieved successfully.",
                    totalCount = assignments.Count,
                    data = assignments
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error retrieving employee training assignments.");

                return StatusCode(500, new
                {
                    message = "An error occurred while retrieving your training assignments.",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "GetMyAssignments request completed. UserId: {UserId}",
                    User.FindFirstValue(
                        ClaimTypes.NameIdentifier));
            }
        }

    }
}

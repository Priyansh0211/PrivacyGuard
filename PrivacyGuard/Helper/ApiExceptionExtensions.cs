using System.Net;
using System.Runtime.ExceptionServices;
using Microsoft.AspNetCore.Mvc;

namespace PrivacyGuard.Helpers
{
    /// <summary>
    /// Used by the catch block of every controller action: logs the exception and turns it into the same
    /// { success, message } answer as the global exception handler in Program.cs.
    /// Unexpected errors never show their details to the client; they are only in the log.
    /// </summary>
    public static class ApiExceptionExtensions
    {
        public static ActionResult HandleException(this ControllerBase controller, Exception ex)
        {
            var context = controller.HttpContext;

            // The client went away, or part of the answer is already sent: no new answer can be written.
            if ((ex is OperationCanceledException && context.RequestAborted.IsCancellationRequested) || context.Response.HasStarted)
                ExceptionDispatchInfo.Capture(ex).Throw();

            var (statusCode, message) = ex switch
            {
                ArgumentException or FormatException => (HttpStatusCode.BadRequest, ex.Message),
                UnauthorizedAccessException => (HttpStatusCode.Forbidden, "Access denied."),
                KeyNotFoundException => (HttpStatusCode.NotFound, ex.Message),
                BadHttpRequestException bad => ((HttpStatusCode)bad.StatusCode, "The request could not be read."),
                _ => (HttpStatusCode.InternalServerError, "An unexpected server error occurred.")
            };

            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(controller.GetType());
            var level = statusCode == HttpStatusCode.InternalServerError ? LogLevel.Error : LogLevel.Warning;
            logger.Log(level, ex, "{Method} {Path} failed with {StatusCode}.",
                context.Request.Method, context.Request.Path, (int)statusCode);

            return new JsonResult(new { success = false, message }) { StatusCode = (int)statusCode };
        }
    }
}

using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

internal static class HttpErrors
{
    public static IResult FromException(Exception ex) => ex switch
    {
        JobException job => Results.Json(
            new ErrorEnvelope(new ErrorBody(job.Code, job.Message)),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: job.StatusCode),
        BadHttpRequestException bad => Results.Json(
            new ErrorEnvelope(new ErrorBody("validation.invalidRequest", bad.Message)),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status400BadRequest),
        _ => Results.Json(
            new ErrorEnvelope(new ErrorBody("internal.error", "An unexpected error occurred.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status500InternalServerError),
    };
}

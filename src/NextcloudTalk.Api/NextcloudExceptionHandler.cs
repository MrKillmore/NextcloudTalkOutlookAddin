using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api;

/// <summary>
/// Translates <see cref="NextcloudException"/> into a problem response the add-in can
/// react to. A 401 tells the taskpane to start the login flow again; everything else
/// is shown to the organizer as-is.
/// </summary>
internal sealed class NextcloudExceptionHandler : IExceptionHandler
{
    private readonly ILogger<NextcloudExceptionHandler> _logger;

    public NextcloudExceptionHandler(ILogger<NextcloudExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not NextcloudException nextcloudException)
        {
            return false;
        }

        var statusCode = nextcloudException.Kind switch
        {
            NextcloudErrorKind.Unauthenticated => StatusCodes.Status401Unauthorized,
            NextcloudErrorKind.InvalidRequest => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status502BadGateway,
        };

        _logger.LogWarning(
            "Nextcloud-Fehler ({Kind}) bei {Method} {Path}: {Message}",
            nextcloudException.Kind,
            httpContext.Request.Method,
            httpContext.Request.Path,
            nextcloudException.Message);

        var problem = TypedResults.Problem(
            detail: nextcloudException.Message,
            statusCode: statusCode,
            title: TitleFor(nextcloudException.Kind));

        await problem.ExecuteAsync(httpContext);
        return true;
    }

    private static string TitleFor(NextcloudErrorKind kind) => kind switch
    {
        NextcloudErrorKind.Unauthenticated => "Anmeldung erforderlich",
        NextcloudErrorKind.InvalidRequest => "Anfrage wurde abgelehnt",
        _ => "Nextcloud nicht verfügbar",
    };
}

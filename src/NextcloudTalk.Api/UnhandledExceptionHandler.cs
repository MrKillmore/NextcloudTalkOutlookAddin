using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NextcloudTalk.Api;

/// <summary>
/// Fängt alles ab, was <see cref="NextcloudExceptionHandler"/> nicht kennt.
/// </summary>
/// <remarks>
/// Ohne diesen Handler beantwortet ASP.NET Core unerwartete Fehler mit einem nackten
/// HTTP 500 ohne Inhalt. Im IIS landet die eigentliche Meldung dann nur im
/// Ereignisprotokoll - der Benutzer im Add-in sieht "Unerwarteter Fehler (500)" und
/// niemand kann daraus etwas ableiten.
///
/// Weitergegeben werden Typ und Meldung, nicht der Stapelüberwachungsbericht: Das
/// genügt zur Einordnung, ohne interne Abläufe offenzulegen. Das Add-in läuft
/// ausschließlich im internen Netz.
/// </remarks>
internal sealed class UnhandledExceptionHandler : IExceptionHandler
{
    private readonly ILogger<UnhandledExceptionHandler> _logger;

    public UnhandledExceptionHandler(ILogger<UnhandledExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        _logger.LogError(
            exception,
            "Unbehandelter Fehler bei {Method} {Path}",
            httpContext.Request.Method,
            httpContext.Request.Path);

        var problem = TypedResults.Problem(
            detail: $"{exception.GetType().Name}: {exception.Message}",
            statusCode: StatusCodes.Status500InternalServerError,
            title: "Unerwarteter Fehler im Add-in-Dienst");

        await problem.ExecuteAsync(httpContext);
        return true;
    }
}

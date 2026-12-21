using NextcloudTalk.Api.Auth;
using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Endpoints;

/// <summary>
/// Resolves the credential handle the add-in sends with every call.
/// </summary>
internal static class SessionContext
{
    /// <summary>
    /// Header carrying the opaque credential handle. A custom header rather than a
    /// cookie: the taskpane is cross-origin, and this keeps the handle out of URLs
    /// and therefore out of proxy and server logs.
    /// </summary>
    public const string HandleHeaderName = "X-Nextcloud-Talk-Handle";

    /// <summary>
    /// Returns the caller's Nextcloud credentials, or <c>null</c> together with a 401
    /// result the endpoint should return unchanged.
    /// </summary>
    public static async Task<(NextcloudCredentials? Credentials, IResult? Challenge)> ResolveAsync(
        HttpContext httpContext,
        ICredentialStore credentialStore,
        CancellationToken cancellationToken)
    {
        var handle = httpContext.Request.Headers[HandleHeaderName].ToString();

        if (string.IsNullOrWhiteSpace(handle))
        {
            return (null, Unauthenticated("Es wurde keine Nextcloud-Anmeldung mitgesendet."));
        }

        var credentials = await credentialStore.GetAsync(handle, cancellationToken);

        return credentials is null
            ? (null, Unauthenticated("Die Nextcloud-Anmeldung ist nicht mehr gültig. Bitte neu anmelden."))
            : (credentials, null);
    }

    public static string? ReadHandle(HttpContext httpContext)
    {
        var handle = httpContext.Request.Headers[HandleHeaderName].ToString();
        return string.IsNullOrWhiteSpace(handle) ? null : handle;
    }

    private static IResult Unauthenticated(string detail) => Results.Problem(
        detail: detail,
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Anmeldung erforderlich");
}

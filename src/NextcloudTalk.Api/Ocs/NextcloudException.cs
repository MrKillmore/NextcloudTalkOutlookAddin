using System.Net;

namespace NextcloudTalk.Api.Ocs;

/// <summary>
/// A Nextcloud request failed in a way the caller can act on. <see cref="Kind"/> is
/// deliberately coarse: the add-in only needs to distinguish "re-authenticate",
/// "your input was wrong" and "something is broken on the server".
/// </summary>
public sealed class NextcloudException : Exception
{
    public NextcloudException(NextcloudErrorKind kind, string message, HttpStatusCode? statusCode = null)
        : base(message)
    {
        Kind = kind;
        StatusCode = statusCode;
    }

    public NextcloudErrorKind Kind { get; }

    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// Maps an HTTP/OCS status code onto an error kind. OCS v2 mirrors the OCS
    /// status code onto the HTTP status code, so one mapping covers both.
    /// </summary>
    public static NextcloudErrorKind KindFor(int statusCode) => statusCode switch
    {
        401 or 403 => NextcloudErrorKind.Unauthenticated,
        400 or 404 or 409 or 422 => NextcloudErrorKind.InvalidRequest,
        _ => NextcloudErrorKind.ServerError,
    };
}

public enum NextcloudErrorKind
{
    /// <summary>App password rejected or revoked - the user has to log in again.</summary>
    Unauthenticated,

    /// <summary>The request itself was wrong (unknown user, bad room name, ...).</summary>
    InvalidRequest,

    /// <summary>Nextcloud is unreachable or answered with something unexpected.</summary>
    ServerError,
}

using System.Text.Json.Serialization;

namespace NextcloudTalk.Api.Auth;

/// <summary>Response of <c>POST /index.php/login/v2</c>.</summary>
internal sealed class LoginFlowStartResponse
{
    [JsonPropertyName("poll")]
    public LoginFlowPollInfo? Poll { get; init; }

    /// <summary>Browser URL where the user authenticates and grants access.</summary>
    [JsonPropertyName("login")]
    public string? Login { get; init; }
}

internal sealed class LoginFlowPollInfo
{
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; init; }
}

/// <summary>Successful response of <c>POST /login/v2/poll</c>, delivered exactly once.</summary>
internal sealed class LoginFlowPollResponse
{
    [JsonPropertyName("server")]
    public string? Server { get; init; }

    [JsonPropertyName("loginName")]
    public string? LoginName { get; init; }

    [JsonPropertyName("appPassword")]
    public string? AppPassword { get; init; }
}

/// <summary>A login the user has started but not yet completed in the browser.</summary>
public sealed record PendingLogin(string LoginId, string LoginUrl, DateTimeOffset ExpiresAt);

/// <summary>Where a pending login stands when the add-in asks.</summary>
public enum LoginStatus
{
    /// <summary>The user has not finished authenticating yet - keep polling.</summary>
    Pending,

    /// <summary>Done. A credential handle is available.</summary>
    Completed,

    /// <summary>Unknown or expired login - start over.</summary>
    Expired,
}

/// <summary>
/// Result of polling a login. <see cref="CredentialHandle"/> is the only thing the
/// add-in ever stores; the app password itself never leaves the service.
/// </summary>
public sealed record LoginPollResult(
    LoginStatus Status,
    string? CredentialHandle = null,
    string? LoginName = null);

namespace NextcloudTalk.Api.Auth;

/// <summary>
/// Nextcloud Login Flow v2: the user authenticates in a real browser window - with
/// 2FA and SSO if configured - and Nextcloud hands back a revocable app password.
/// The user never types a password into the add-in.
/// </summary>
public interface ILoginFlowService
{
    /// <summary>Begins a login and returns the URL the add-in must open for the user.</summary>
    Task<PendingLogin> StartAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Asks Nextcloud once whether the login finished. On success the app password is
    /// stored and a credential handle is returned.
    /// </summary>
    Task<LoginPollResult> PollAsync(string loginId, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the app password in Nextcloud and forgets the handle. Best effort: the
    /// handle is dropped locally even if Nextcloud cannot be reached.
    /// </summary>
    Task SignOutAsync(string credentialHandle, CancellationToken cancellationToken);
}

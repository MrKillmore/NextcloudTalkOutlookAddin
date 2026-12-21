using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Auth;

/// <summary>
/// Holds Nextcloud app passwords on behalf of users. The add-in only ever sees an
/// opaque handle, so a compromised mailbox does not leak a usable Nextcloud credential.
/// </summary>
public interface ICredentialStore
{
    /// <summary>Stores credentials and returns the handle the add-in should keep.</summary>
    Task<string> SaveAsync(NextcloudCredentials credentials, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a handle. Returns <c>null</c> for unknown, expired or tampered
    /// handles - all of which mean "send the user through the login flow again".
    /// </summary>
    Task<NextcloudCredentials?> GetAsync(string handle, CancellationToken cancellationToken);

    /// <summary>Forgets a handle. Idempotent.</summary>
    Task DeleteAsync(string handle, CancellationToken cancellationToken);
}

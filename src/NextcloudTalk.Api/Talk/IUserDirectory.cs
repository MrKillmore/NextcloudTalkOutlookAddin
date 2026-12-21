using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Talk;

/// <summary>
/// Maps Outlook attendee e-mail addresses onto Nextcloud accounts.
/// </summary>
public interface IUserDirectory
{
    /// <summary>
    /// Looks up the Nextcloud account for an e-mail address, or <c>null</c> when there
    /// is no unambiguous match. Runs as the given user, so it can only see accounts
    /// that user is allowed to see.
    /// </summary>
    Task<string?> ResolveUserIdAsync(
        NextcloudCredentials credentials,
        string emailAddress,
        CancellationToken cancellationToken);
}

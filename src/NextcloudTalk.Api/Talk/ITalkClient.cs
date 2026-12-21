using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Talk;

/// <summary>
/// The Nextcloud Talk operations the add-in needs. Everything runs as the signed-in
/// user (via their app password), never as a service account, so conversations are
/// owned and moderated by the actual meeting organizer.
/// </summary>
public interface ITalkClient
{
    Task<TalkRoom> CreateRoomAsync(
        NextcloudCredentials credentials,
        CreateTalkRoomRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a conversation. Only the owner or a moderator may do this - which the
    /// organizer is, since they created it.
    /// </summary>
    /// <returns>
    /// <c>false</c> if the conversation was already gone, <c>true</c> if this call
    /// removed it. Deleting something that no longer exists is not an error here:
    /// the caller wanted it gone, and it is.
    /// </returns>
    Task<bool> DeleteRoomAsync(
        NextcloudCredentials credentials,
        string roomToken,
        CancellationToken cancellationToken);

    Task<ParticipantResult> AddParticipantAsync(
        NextcloudCredentials credentials,
        string roomToken,
        string identifier,
        string source,
        CancellationToken cancellationToken);

    Task SetDescriptionAsync(
        NextcloudCredentials credentials,
        string roomToken,
        string description,
        CancellationToken cancellationToken);

    Task SetLobbyAsync(
        NextcloudCredentials credentials,
        string roomToken,
        TalkLobbyState state,
        DateTimeOffset? resetAt,
        CancellationToken cancellationToken);
}

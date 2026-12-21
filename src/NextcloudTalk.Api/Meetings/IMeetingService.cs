using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Meetings;

/// <summary>
/// Turns an Outlook appointment into a Nextcloud Talk conversation.
/// </summary>
public interface IMeetingService
{
    Task<CreateMeetingResponse> CreateAsync(
        NextcloudCredentials credentials,
        CreateMeetingRequest request,
        CancellationToken cancellationToken);
}

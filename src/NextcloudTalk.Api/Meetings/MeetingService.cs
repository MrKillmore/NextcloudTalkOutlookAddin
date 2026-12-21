using System.Globalization;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;
using NextcloudTalk.Api.Talk;

namespace NextcloudTalk.Api.Meetings;

internal sealed class MeetingService : IMeetingService
{
    private readonly ITalkClient _talk;
    private readonly IUserDirectory _directory;
    private readonly NextcloudOptions _options;
    private readonly ILogger<MeetingService> _logger;

    public MeetingService(
        ITalkClient talk,
        IUserDirectory directory,
        IOptions<NextcloudOptions> options,
        ILogger<MeetingService> logger)
    {
        _talk = talk;
        _directory = directory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<CreateMeetingResponse> CreateAsync(
        NextcloudCredentials credentials,
        CreateMeetingRequest request,
        CancellationToken cancellationToken)
    {
        // Outlook gives the add-in a narrow window to write back into the appointment
        // form, and inviting attendees costs one round trip each. Cap the whole
        // operation so a large attendee list degrades into a usable room with a partial
        // invitation report rather than a hung dialog.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(_options.MeetingCreationTimeoutSeconds));

        var roomName = BuildRoomName(request.Subject);

        var room = await _talk.CreateRoomAsync(
            credentials,
            new CreateTalkRoomRequest
            {
                Name = roomName,
                Description = BuildDescription(request),
                Password = request.Password,
                LobbyUntil = _options.EnableLobbyUntilStart ? request.Start : null,
                Start = request.Start,
                End = request.End,
            },
            budget.Token);

        var invitations = await InviteAttendeesAsync(
            credentials, room.Token, request.Attendees, request.OrganizerEmail, budget.Token);

        return new CreateMeetingResponse(
            room.Token,
            _options.BuildRoomUrl(room.Token),
            room.DisplayName is { Length: > 0 } displayName ? displayName : roomName,
            invitations);
    }

    private async Task<InvitationSummary> InviteAttendeesAsync(
        NextcloudCredentials credentials,
        string roomToken,
        IEnumerable<string> attendees,
        string? organizerEmail,
        CancellationToken cancellationToken)
    {
        var addresses = NormalizeAddresses(attendees, organizerEmail);
        if (addresses.Count == 0)
        {
            return InvitationSummary.Empty;
        }

        var invitedAsUsers = new List<string>();
        var invitedAsGuests = new List<string>();
        var externalsViaLink = new List<string>();
        var failed = new List<FailedInvitation>();

        foreach (var address in addresses)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                // Out of budget. The room exists and the organizer gets the link; the
                // remaining people can be added in Talk, and we say so explicitly.
                failed.Add(new FailedInvitation(
                    address,
                    "Zeitbudget erschöpft - bitte in Talk manuell hinzufügen."));
                continue;
            }

            var userId = _options.ResolveAttendeesToAccounts
                ? await _directory.ResolveUserIdAsync(credentials, address, cancellationToken)
                : null;

            if (userId is not null)
            {
                var result = await _talk.AddParticipantAsync(
                    credentials, roomToken, userId, TalkParticipantSource.Users, cancellationToken);

                Record(result, address, invitedAsUsers, failed);
                continue;
            }

            if (!_options.InviteExternalsAsEmailGuests)
            {
                // Not a failure: this is the configured outcome. They join through the
                // public link in the Outlook invitation. Reporting it as failed would
                // tell the organizer "3 attendees could not be invited" for what the
                // instance deliberately asked for.
                externalsViaLink.Add(address);
                continue;
            }

            var guestResult = await _talk.AddParticipantAsync(
                credentials, roomToken, address, TalkParticipantSource.Emails, cancellationToken);

            Record(guestResult, address, invitedAsGuests, failed);
        }

        _logger.LogInformation(
            "Unterhaltung {Token}: {Users} Konten, {Guests} Gäste, {ViaLink} über Link, {Failed} fehlgeschlagen.",
            roomToken, invitedAsUsers.Count, invitedAsGuests.Count, externalsViaLink.Count, failed.Count);

        return new InvitationSummary(
            [.. invitedAsUsers], [.. invitedAsGuests], [.. externalsViaLink], [.. failed]);
    }

    private static void Record(
        ParticipantResult result,
        string address,
        List<string> succeeded,
        List<FailedInvitation> failed)
    {
        if (result.Added)
        {
            succeeded.Add(address);
        }
        else
        {
            failed.Add(new FailedInvitation(address, result.Error ?? "Unbekannter Fehler."));
        }
    }

    /// <summary>
    /// Trims, de-duplicates and drops anything that is not an e-mail address, plus the
    /// organizer themselves.
    /// </summary>
    /// <remarks>
    /// Dropping the organizer matters more than it looks: they already own the
    /// conversation, and Nextcloud's account lookup deliberately never returns the
    /// searching user - so their address would fall through to the e-mail-guest path
    /// and Talk would mail them an invitation to their own meeting.
    /// </remarks>
    private static List<string> NormalizeAddresses(IEnumerable<string> attendees, string? organizerEmail)
    {
        var organizer = organizerEmail?.Trim();

        return attendees
            .Where(address => !string.IsNullOrWhiteSpace(address))
            .Select(address => address.Trim())
            .Where(address => address.Contains('@', StringComparison.Ordinal))
            .Where(address => string.IsNullOrEmpty(organizer) ||
                              !address.Equals(organizer, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string BuildRoomName(string subject)
    {
        var trimmed = subject.Trim();
        return trimmed.Length == 0 ? "Besprechung" : trimmed;
    }

    /// <summary>
    /// Puts the meeting window into the conversation description so the room is still
    /// self-explanatory to someone who opens it from Talk rather than from Outlook.
    /// </summary>
    private static string? BuildDescription(CreateMeetingRequest request)
    {
        if (request.Start is not { } start)
        {
            return null;
        }

        var culture = CultureInfo.GetCultureInfo("de-DE");
        var text = $"Outlook-Besprechung am {start.ToString("dddd, d. MMMM yyyy, HH:mm", culture)}";

        if (request.End is { } end && end > start)
        {
            text += $" bis {end.ToString("HH:mm", culture)}";
        }

        return text + " Uhr.";
    }
}

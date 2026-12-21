using System.ComponentModel.DataAnnotations;

namespace NextcloudTalk.Api.Meetings;

/// <summary>
/// What the Outlook add-in sends when the organizer adds a Talk meeting to an
/// appointment. Dates come from the appointment form, attendees from its
/// required/optional recipient lists.
/// </summary>
public sealed class CreateMeetingRequest
{
    [Required]
    [MaxLength(255)]
    public string Subject { get; set; } = string.Empty;

    public DateTimeOffset? Start { get; set; }

    public DateTimeOffset? End { get; set; }

    /// <summary>Attendee e-mail addresses from the appointment.</summary>
    public string[] Attendees { get; set; } = [];

    /// <summary>
    /// The organizer's own address. Outlook recipient lists regularly include the
    /// organizer, and they are already the conversation's owner - inviting them again
    /// would add them as an e-mail guest to their own room and send them a Talk
    /// invitation for a meeting they created.
    /// </summary>
    public string? OrganizerEmail { get; set; }

    /// <summary>Optional join password for the conversation.</summary>
    [MaxLength(200)]
    public string? Password { get; set; }
}

/// <summary>
/// The created conversation plus a per-attendee report, so the add-in can tell the
/// organizer who was actually invited.
/// </summary>
public sealed record CreateMeetingResponse(
    string RoomToken,
    string RoomUrl,
    string RoomName,
    InvitationSummary Invitations);

/// <summary>
/// Who ended up in the conversation. Members are e-mail addresses as they appeared in
/// the appointment, so the add-in can show them back to the organizer verbatim.
/// </summary>
public sealed record InvitationSummary(
    string[] InvitedAsUsers,
    string[] InvitedAsGuests,
    string[] ExternalsViaLink,
    FailedInvitation[] Failed)
{
    public static InvitationSummary Empty { get; } = new([], [], [], []);
}

/// <summary>
/// An attendee Talk actually refused. Attendees who are simply meant to join via the
/// public link are not failures and belong in
/// <see cref="InvitationSummary.ExternalsViaLink"/>.
/// </summary>
public sealed record FailedInvitation(string EmailAddress, string Reason);

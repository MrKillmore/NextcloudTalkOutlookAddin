using System.ComponentModel.DataAnnotations;

namespace NextcloudTalk.Api.Configuration;

/// <summary>
/// Everything about the Nextcloud instance we talk to. Note there are no
/// credentials here: the add-in acts as the signed-in user via Login Flow v2,
/// so the service never holds a shared service account.
/// </summary>
public sealed class NextcloudOptions
{
    public const string SectionName = "Nextcloud";

    /// <summary>Named <see cref="HttpClient"/> preconfigured with <see cref="BaseUrl"/>.</summary>
    public const string HttpClientName = "Nextcloud";

    /// <summary>Base URL of the instance, without a trailing path (e.g. https://cloud.example.com).</summary>
    [Required]
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// How long a single Nextcloud call may take. Kept short because the Outlook
    /// appointment form only gives the add-in a narrow window to write back.
    /// </summary>
    [Range(1, 120)]
    public int RequestTimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// Budget for the whole "create room and invite everyone" operation. Attendee
    /// invitations are added one call at a time, so a large meeting must not be able
    /// to stall the appointment form indefinitely.
    /// </summary>
    [Range(5, 300)]
    public int MeetingCreationTimeoutSeconds { get; set; } = 40;

    /// <summary>Talk truncates long descriptions; we do it ourselves to keep errors out of the UI.</summary>
    [Range(100, 4000)]
    public int MaxDescriptionLength { get; set; } = 500;

    /// <summary>
    /// Whether attendee e-mail addresses should be resolved against Nextcloud accounts
    /// so colleagues join as real users instead of as e-mail guests.
    /// </summary>
    public bool ResolveAttendeesToAccounts { get; set; } = true;

    /// <summary>
    /// Whether attendees without a Nextcloud account are invited as e-mail guests.
    /// Turn this off if Talk's own invitation mails would duplicate the Outlook invite.
    /// </summary>
    public bool InviteExternalsAsEmailGuests { get; set; } = true;

    /// <summary>
    /// Keep non-moderators in the lobby until the meeting starts, so nobody drops
    /// into the room hours early.
    /// </summary>
    public bool EnableLobbyUntilStart { get; set; } = true;

    /// <summary>
    /// Legt Räume als Termin-Unterhaltungen an, damit Talk sie nach Ablauf selbst
    /// entfernt (Serverwert <c>retention_event_room</c>, hier 28 Tage).
    /// </summary>
    /// <remarks>
    /// Nötig, weil Outlook kein Ereignis für abgesagte Besprechungen kennt: Ohne das
    /// blieben Räume abgesagter Termine unbegrenzt liegen. Nimmt die Instanz den
    /// Wert nicht an, wird der Raum gewöhnlich angelegt und eine Warnung
    /// protokolliert - abschalten lässt sich der Versuch hiermit.
    /// </remarks>
    public bool MarkRoomsAsEventRooms { get; set; } = true;

    /// <summary>Normalized base URL without a trailing slash.</summary>
    public string NormalizedBaseUrl => BaseUrl.TrimEnd('/');

    /// <summary>Public join link for a conversation token.</summary>
    public string BuildRoomUrl(string token) => $"{NormalizedBaseUrl}/call/{token}";
}

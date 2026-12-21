using System.Text.Json.Serialization;

namespace NextcloudTalk.Api.Talk;

/// <summary>
/// Conversation types accepted by <c>POST /room</c>.
/// Values come from the Talk API constants list.
/// </summary>
public enum TalkRoomType
{
    OneToOne = 1,
    Group = 2,
    Public = 3,
}

/// <summary>
/// Werte für <c>objectType</c> beim Anlegen einer Unterhaltung.
/// </summary>
public static class TalkObjectType
{
    /// <summary>
    /// Termin-Unterhaltung. <c>objectId</c> trägt dann <c>start#ende</c> als
    /// Unix-Zeitstempel, und Talks Aufräumlauf entfernt sie nach Ablauf selbst.
    /// </summary>
    public const string Event = "event";
}

/// <summary>
/// Where a participant comes from - the <c>source</c> parameter of
/// <c>POST /room/{token}/participants</c>.
/// </summary>
public static class TalkParticipantSource
{
    public const string Users = "users";
    public const string Groups = "groups";
    public const string Emails = "emails";
    public const string Circles = "circles";
}

/// <summary>
/// Lobby states for <c>PUT /room/{token}/webinar/lobby</c>.
/// </summary>
public enum TalkLobbyState
{
    None = 0,

    /// <summary>Everyone except moderators waits in the lobby.</summary>
    NonModerators = 1,
}

/// <summary>
/// The subset of Talk's conversation object we actually use. Talk returns a large
/// object here; deserializing only what we need keeps us tolerant of version drift.
/// </summary>
public sealed class TalkRoom
{
    [JsonPropertyName("token")]
    public string Token { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("type")]
    public int Type { get; init; }
}

/// <summary>
/// What the add-in asks for when the organizer clicks the ribbon button.
/// </summary>
public sealed record CreateTalkRoomRequest
{
    /// <summary>Conversation name - normally the Outlook meeting subject.</summary>
    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Optional join password for the conversation.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// Zeitraum der Besprechung. Ist er bekannt, kann die Unterhaltung als
    /// Termin-Unterhaltung angelegt werden, die Talk selbst wieder aufräumt.
    /// </summary>
    public DateTimeOffset? Start { get; init; }

    public DateTimeOffset? End { get; init; }

    /// <summary>
    /// When set, non-moderators wait in the lobby until this moment - normally the
    /// meeting start. Talk releases the lobby automatically.
    /// </summary>
    public DateTimeOffset? LobbyUntil { get; init; }
}

/// <summary>
/// Outcome of adding one participant, so the add-in can tell the organizer which
/// invitations landed and which did not.
/// </summary>
public sealed record ParticipantResult(
    string Identifier,
    string Source,
    bool Added,
    string? Error = null);

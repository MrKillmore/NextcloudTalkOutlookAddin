using System.Net;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Talk;

/// <summary>
/// Talk conversations over the OCS REST API (spreed API v4, Nextcloud 22+).
/// </summary>
internal sealed class TalkClient : ITalkClient
{
    private const string ApiBase = "ocs/v2.php/apps/spreed/api/v4";

    private readonly OcsClient _ocs;
    private readonly NextcloudOptions _options;
    private readonly ILogger<TalkClient> _logger;

    public TalkClient(
        IHttpClientFactory httpClientFactory,
        IOptions<NextcloudOptions> options,
        ILogger<TalkClient> logger)
    {
        _ocs = new OcsClient(httpClientFactory.CreateClient(NextcloudOptions.HttpClientName));
        _options = options.Value;
        _logger = logger;
    }

    public async Task<TalkRoom> CreateRoomAsync(
        NextcloudCredentials credentials,
        CreateTalkRoomRequest request,
        CancellationToken cancellationToken)
    {
        // Talk caps conversation names at 255 characters and rejects longer ones.
        var form = new Dictionary<string, string>
        {
            ["roomType"] = ((int)TalkRoomType.Public).ToString(),
            ["roomName"] = Truncate(request.Name, 255),
        };

        // Set with the same call rather than afterwards, so a public room never exists
        // unprotected - not even briefly. Needs the "conversation-creation-password"
        // capability (Talk 20+); older instances would silently ignore the parameter
        // and leave the room open.
        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            form["password"] = request.Password;
        }

        var room = await CreateRoomCoreAsync(credentials, form, request, cancellationToken);

        if (string.IsNullOrWhiteSpace(room.Token))
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                "Talk hat eine Unterhaltung angelegt, aber kein Token zurückgegeben.");
        }

        _logger.LogInformation(
            "Talk-Unterhaltung {Token} für {LoginName} angelegt.",
            room.Token, credentials.LoginName);

        // The remaining settings are separate endpoints in Talk's API. Each is
        // optional: a failure here leaves a usable conversation behind, so we log
        // and continue rather than discard a room the organizer can already use.
        if (!string.IsNullOrWhiteSpace(request.Description))
        {
            await TrySettingAsync(
                "Beschreibung",
                room.Token,
                () => SetDescriptionAsync(credentials, room.Token, request.Description!, cancellationToken));
        }

        if (request.LobbyUntil is { } lobbyUntil && lobbyUntil > DateTimeOffset.UtcNow)
        {
            await TrySettingAsync(
                "Warteraum",
                room.Token,
                () => SetLobbyAsync(
                    credentials, room.Token, TalkLobbyState.NonModerators, lobbyUntil, cancellationToken));
        }

        return room;
    }

    /// <summary>
    /// Legt die Unterhaltung an - nach Möglichkeit als Termin-Unterhaltung.
    /// </summary>
    /// <remarks>
    /// Termin-Unterhaltungen (<c>objectType=event</c> mit <c>objectId</c> im Format
    /// <c>start#ende</c> als Unix-Zeitstempel) räumt Talk selbst wieder ab: Sein
    /// Aufräumlauf löscht sie, sobald Endzeit und letzte Aktivität älter sind als
    /// <c>retention_event_room</c>. Genau deshalb nutzen wir sie - Outlook kennt kein
    /// Ereignis für abgesagte Besprechungen, verwaiste Räume blieben sonst liegen.
    ///
    /// Der Wert steht nicht in der API-Dokumentation, die weiterhin nur <c>room</c>
    /// führt. Lehnt die Instanz ihn ab, wird deshalb ohne ihn erneut angelegt statt
    /// die Besprechung scheitern zu lassen.
    /// </remarks>
    private async Task<TalkRoom> CreateRoomCoreAsync(
        NextcloudCredentials credentials,
        Dictionary<string, string> form,
        CreateTalkRoomRequest request,
        CancellationToken cancellationToken)
    {
        var alsTermin =
            _options.MarkRoomsAsEventRooms &&
            request.Start is { } start &&
            request.End is { } ende &&
            ende > start;

        if (!alsTermin)
        {
            return await _ocs.SendAsync<TalkRoom>(
                HttpMethod.Post, $"{ApiBase}/room", credentials, form, cancellationToken);
        }

        var mitTermin = new Dictionary<string, string>(form)
        {
            ["objectType"] = TalkObjectType.Event,
            ["objectId"] = $"{request.Start!.Value.ToUnixTimeSeconds()}#{request.End!.Value.ToUnixTimeSeconds()}",
        };

        try
        {
            var room = await _ocs.SendAsync<TalkRoom>(
                HttpMethod.Post, $"{ApiBase}/room", credentials, mitTermin, cancellationToken);

            _logger.LogInformation(
                "Unterhaltung als Termin-Unterhaltung angelegt - Talk räumt sie nach Ablauf selbst ab.");

            return room;
        }
        catch (NextcloudException ex) when (ex.Kind == NextcloudErrorKind.InvalidRequest)
        {
            _logger.LogWarning(
                "Diese Instanz nimmt objectType=event nicht an ({Reason}). Die Unterhaltung wird " +
                "gewöhnlich angelegt und muss von Hand entfernt werden. Über " +
                "'{Section}:{Key}' lässt sich der Versuch abschalten.",
                ex.Message, NextcloudOptions.SectionName, nameof(NextcloudOptions.MarkRoomsAsEventRooms));

            return await _ocs.SendAsync<TalkRoom>(
                HttpMethod.Post, $"{ApiBase}/room", credentials, form, cancellationToken);
        }
    }

    public async Task<bool> DeleteRoomAsync(
        NextcloudCredentials credentials,
        string roomToken,
        CancellationToken cancellationToken)
    {
        try
        {
            await _ocs.SendAsync(
                HttpMethod.Delete,
                $"{ApiBase}/room/{Uri.EscapeDataString(roomToken)}",
                credentials,
                form: null,
                cancellationToken);

            _logger.LogInformation(
                "Talk-Unterhaltung {Token} von {LoginName} gelöscht.", roomToken, credentials.LoginName);

            return true;
        }
        catch (NextcloudException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Already deleted - in Talk directly, or by a second click. The caller's
            // goal is met, so this is a no-op rather than a failure.
            _logger.LogInformation(
                "Talk-Unterhaltung {Token} war bereits gelöscht.", roomToken);

            return false;
        }
    }

    public async Task<ParticipantResult> AddParticipantAsync(
        NextcloudCredentials credentials,
        string roomToken,
        string identifier,
        string source,
        CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>
        {
            ["newParticipant"] = identifier,
            ["source"] = source,
        };

        try
        {
            // Talk answers with the new attendee id, which we have no use for.
            await _ocs.SendAsync(
                HttpMethod.Post,
                $"{ApiBase}/room/{Uri.EscapeDataString(roomToken)}/participants",
                credentials,
                form,
                cancellationToken);

            return new ParticipantResult(identifier, source, Added: true);
        }
        catch (NextcloudException ex) when (ex.Kind != NextcloudErrorKind.Unauthenticated)
        {
            // One bad address must not sink the whole invitation. An expired app
            // password is different - that one has to reach the caller.
            _logger.LogWarning(
                "Teilnehmer {Identifier} ({Source}) konnte nicht zu {Token} hinzugefügt werden: {Reason}",
                identifier, source, roomToken, ex.Message);

            return new ParticipantResult(identifier, source, Added: false, ex.Message);
        }
    }

    public Task SetDescriptionAsync(
        NextcloudCredentials credentials,
        string roomToken,
        string description,
        CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>
        {
            ["description"] = Truncate(description, _options.MaxDescriptionLength),
        };

        return _ocs.SendAsync(
            HttpMethod.Put,
            $"{ApiBase}/room/{Uri.EscapeDataString(roomToken)}/description",
            credentials,
            form,
            cancellationToken);
    }

    public Task SetLobbyAsync(
        NextcloudCredentials credentials,
        string roomToken,
        TalkLobbyState state,
        DateTimeOffset? resetAt,
        CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>
        {
            ["state"] = ((int)state).ToString(),
        };

        // Talk expects a Unix timestamp; omitting the timer means "no automatic reset".
        if (resetAt is { } timer)
        {
            form["timer"] = timer.ToUnixTimeSeconds().ToString();
        }

        return _ocs.SendAsync(
            HttpMethod.Put,
            $"{ApiBase}/room/{Uri.EscapeDataString(roomToken)}/webinar/lobby",
            credentials,
            form,
            cancellationToken);
    }

    private async Task TrySettingAsync(string what, string roomToken, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (NextcloudException ex)
        {
            _logger.LogWarning(
                "{What} konnte für Unterhaltung {Token} nicht gesetzt werden: {Reason}",
                what, roomToken, ex.Message);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}

using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;
using NextcloudTalk.Api.Talk;
using NextcloudTalk.Api.Tests.Fakes;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class TalkClientTests
{
    private static readonly NextcloudCredentials Credentials = new("m.mustermann", "app-password");

    [Fact]
    public async Task CreateRoomAsync_creates_a_public_conversation_and_returns_its_token()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","displayName":"Projektabstimmung","type":3}""");

        var client = CreateClient(handler);

        var room = await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Projektabstimmung" },
            CancellationToken.None);

        Assert.Equal("abc123", room.Token);
        Assert.Equal("Projektabstimmung", room.DisplayName);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/ocs/v2.php/apps/spreed/api/v4/room", request.Uri.AbsolutePath);

        // Without the OCS-APIRequest header Nextcloud answers with a CSRF error.
        Assert.True(request.HasOcsHeader);

        Assert.Contains("roomType=3", request.Body);
        Assert.Contains("roomName=Projektabstimmung", request.Body);

        var expectedAuth = Convert.ToBase64String(Encoding.UTF8.GetBytes("m.mustermann:app-password"));
        Assert.Equal(expectedAuth, request.BasicAuthParameter);
    }

    [Fact]
    public async Task CreateRoomAsync_truncates_names_beyond_the_255_character_limit()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = new string('x', 300) },
            CancellationToken.None);

        var body = Assert.Single(handler.Requests).Body;
        Assert.Contains("roomName=" + new string('x', 255) + "&", body + "&");
        Assert.DoesNotContain(new string('x', 256), body);
    }

    [Fact]
    public async Task CreateRoomAsync_marks_the_room_as_an_event_room_so_Talk_cleans_it_up()
    {
        // Outlook kennt kein Ereignis für abgesagte Besprechungen. Termin-Unterhaltungen
        // entfernt Talk nach Ablauf selbst - sonst bleiben verwaiste Räume liegen.
        var start = new DateTimeOffset(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
        var ende = start.AddHours(1);

        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung", Start = start, End = ende },
            CancellationToken.None);

        var body = Assert.Single(handler.Requests).Body;
        Assert.Contains("objectType=event", body);
        Assert.Contains($"objectId={start.ToUnixTimeSeconds()}%23{ende.ToUnixTimeSeconds()}", body);
    }

    [Fact]
    public async Task CreateRoomAsync_falls_back_to_a_plain_room_when_the_instance_rejects_the_event_type()
    {
        // objectType=event steht nicht in der API-Dokumentation. Lehnt eine Instanz den
        // Wert ab, darf daran nicht die ganze Besprechung scheitern.
        var start = new DateTimeOffset(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);

        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(400, "[]", message: "Invalid object type")
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler);

        var room = await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung", Start = start, End = start.AddHours(1) },
            CancellationToken.None);

        Assert.Equal("abc123", room.Token);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("objectType=event", handler.Requests[0].Body);
        Assert.DoesNotContain("objectType", handler.Requests[1].Body);
    }

    [Fact]
    public async Task CreateRoomAsync_omits_the_event_type_without_a_meeting_window()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung" },
            CancellationToken.None);

        Assert.DoesNotContain("objectType", Assert.Single(handler.Requests).Body);
    }

    [Fact]
    public async Task CreateRoomAsync_omits_the_event_type_when_it_is_switched_off()
    {
        var start = new DateTimeOffset(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);

        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler, options => options.MarkRoomsAsEventRooms = false);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung", Start = start, End = start.AddHours(1) },
            CancellationToken.None);

        Assert.DoesNotContain("objectType", Assert.Single(handler.Requests).Body);
    }

    [Fact]
    public async Task CreateRoomAsync_sets_the_password_in_the_same_call_that_creates_the_room()
    {
        // A public room must never exist without its password, not even for the moment
        // between two requests. Needs the "conversation-creation-password" capability.
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung", Password = "geheim123" },
            CancellationToken.None);

        // One request only - no follow-up call to a password endpoint.
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/ocs/v2.php/apps/spreed/api/v4/room", request.Uri.AbsolutePath);
        Assert.Contains("password=geheim123", request.Body);
    }

    [Fact]
    public async Task CreateRoomAsync_omits_the_password_field_when_none_was_requested()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung" },
            CancellationToken.None);

        Assert.DoesNotContain("password", Assert.Single(handler.Requests).Body);
    }

    [Fact]
    public async Task CreateRoomAsync_still_returns_the_room_when_an_optional_setting_fails()
    {
        // The room itself is created, but setting the description is rejected. A usable
        // conversation must survive that - the organizer already has a link to share.
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""")
            .RespondWithOcs(400, "[]", message: "Description too long");

        var client = CreateClient(handler);

        var room = await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung", Description = "Beschreibung" },
            CancellationToken.None);

        Assert.Equal("abc123", room.Token);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task CreateRoomAsync_reports_a_rejected_app_password_as_unauthenticated()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(401, "[]", message: "Current user is not logged in");

        var client = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<NextcloudException>(() => client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung" },
            CancellationToken.None));

        Assert.Equal(NextcloudErrorKind.Unauthenticated, exception.Kind);
    }

    [Fact]
    public async Task CreateRoomAsync_reports_an_html_error_page_as_a_server_error()
    {
        // A reverse proxy error page or a login redirect never reaches the OCS layer.
        var handler = new StubHttpMessageHandler()
            .RespondWith(HttpStatusCode.BadGateway, "<html>502 Bad Gateway</html>", "text/html");

        var client = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<NextcloudException>(() => client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung" },
            CancellationToken.None));

        Assert.Equal(NextcloudErrorKind.ServerError, exception.Kind);
        Assert.Contains("text/html", exception.Message);
    }

    [Fact]
    public async Task CreateRoomAsync_sets_the_lobby_timer_to_the_meeting_start()
    {
        var start = DateTimeOffset.UtcNow.AddHours(3);

        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""")
            .RespondWithOcs(200, "[]");

        var client = CreateClient(handler);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung", LobbyUntil = start },
            CancellationToken.None);

        var lobbyRequest = handler.Requests[1];
        Assert.Equal(HttpMethod.Put, lobbyRequest.Method);
        Assert.Equal("/ocs/v2.php/apps/spreed/api/v4/room/abc123/webinar/lobby", lobbyRequest.Uri.AbsolutePath);
        Assert.Contains("state=1", lobbyRequest.Body);
        Assert.Contains($"timer={start.ToUnixTimeSeconds()}", lobbyRequest.Body);
    }

    [Fact]
    public async Task CreateRoomAsync_skips_a_lobby_that_would_already_be_over()
    {
        // A meeting scheduled in the past must not be locked behind a lobby that never
        // opens on its own.
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(201, """{"token":"abc123","type":3}""");

        var client = CreateClient(handler);

        await client.CreateRoomAsync(
            Credentials,
            new CreateTalkRoomRequest { Name = "Besprechung", LobbyUntil = DateTimeOffset.UtcNow.AddHours(-1) },
            CancellationToken.None);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task DeleteRoomAsync_removes_the_conversation()
    {
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, "[]");
        var client = CreateClient(handler);

        var deleted = await client.DeleteRoomAsync(Credentials, "abc123", CancellationToken.None);

        Assert.True(deleted);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("/ocs/v2.php/apps/spreed/api/v4/room/abc123", request.Uri.AbsolutePath);
    }

    [Fact]
    public async Task DeleteRoomAsync_accepts_a_success_response_that_carries_no_payload()
    {
        // Regression: OCS answers DELETE with "data": null. Demanding a payload turned
        // every successful deletion into a 502 - the rooms were gone, the caller was
        // told it had failed.
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, "null");
        var client = CreateClient(handler);

        Assert.True(await client.DeleteRoomAsync(Credentials, "abc123", CancellationToken.None));
    }

    [Fact]
    public async Task DeleteRoomAsync_treats_an_already_deleted_room_as_success()
    {
        // The organizer wanted the room gone. If someone removed it in Talk first, that
        // goal is met - reporting an error would only confuse them.
        var handler = new StubHttpMessageHandler().RespondWithOcs(404, "[]", message: "Room not found");
        var client = CreateClient(handler);

        var deleted = await client.DeleteRoomAsync(Credentials, "abc123", CancellationToken.None);

        Assert.False(deleted);
    }

    [Fact]
    public async Task DeleteRoomAsync_propagates_a_refusal_that_is_not_a_missing_room()
    {
        // 403 means the user may not delete this conversation - that has to surface.
        var handler = new StubHttpMessageHandler().RespondWithOcs(403, "[]", message: "Forbidden");
        var client = CreateClient(handler);

        await Assert.ThrowsAsync<NextcloudException>(() =>
            client.DeleteRoomAsync(Credentials, "abc123", CancellationToken.None));
    }

    [Fact]
    public async Task AddParticipantAsync_reports_a_rejected_address_without_throwing()
    {
        // One unknown address must not sink the invitation for everyone else.
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(404, "[]", message: "User not found");

        var client = CreateClient(handler);

        var result = await client.AddParticipantAsync(
            Credentials, "abc123", "gast@extern.test", TalkParticipantSource.Emails, CancellationToken.None);

        Assert.False(result.Added);
        Assert.Equal("gast@extern.test", result.Identifier);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task AddParticipantAsync_propagates_an_expired_app_password()
    {
        // Unlike a bad address, an expired credential has to reach the caller so the
        // add-in can send the user back through the login flow.
        var handler = new StubHttpMessageHandler()
            .RespondWithOcs(401, "[]", message: "Current user is not logged in");

        var client = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<NextcloudException>(() => client.AddParticipantAsync(
            Credentials, "abc123", "kollege", TalkParticipantSource.Users, CancellationToken.None));

        Assert.Equal(NextcloudErrorKind.Unauthenticated, exception.Kind);
    }

    [Fact]
    public async Task AddParticipantAsync_sends_the_identifier_and_source_Talk_expects()
    {
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, """{"attendeeId":42}""");
        var client = CreateClient(handler);

        await client.AddParticipantAsync(
            Credentials, "abc123", "gast@extern.test", TalkParticipantSource.Emails, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/ocs/v2.php/apps/spreed/api/v4/room/abc123/participants", request.Uri.AbsolutePath);
        Assert.Contains("source=emails", request.Body);
        Assert.Contains("newParticipant=gast%40extern.test", request.Body);
    }

    private static TalkClient CreateClient(
        StubHttpMessageHandler handler,
        Action<NextcloudOptions>? configure = null)
    {
        var options = new NextcloudOptions { BaseUrl = "https://cloud.example.test" };
        configure?.Invoke(options);

        return new TalkClient(
            new StubHttpClientFactory(handler),
            Options.Create(options),
            NullLogger<TalkClient>.Instance);
    }
}

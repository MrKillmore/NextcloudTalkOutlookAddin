using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Meetings;
using NextcloudTalk.Api.Ocs;
using NextcloudTalk.Api.Talk;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class MeetingServiceTests
{
    private static readonly NextcloudCredentials Credentials = new("m.mustermann", "app-password");

    [Fact]
    public async Task Builds_the_join_link_from_the_configured_base_url()
    {
        var talk = new RecordingTalkClient();
        var service = CreateService(talk, new FakeUserDirectory());

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "Projektabstimmung" },
            CancellationToken.None);

        Assert.Equal("https://cloud.example.test/call/room-token", response.RoomUrl);
        Assert.Equal("room-token", response.RoomToken);
    }

    [Fact]
    public async Task Invites_colleagues_as_accounts_and_everyone_else_as_guests()
    {
        var directory = new FakeUserDirectory
        {
            ["a.schmidt@firma.test"] = "a.schmidt",
        };

        var talk = new RecordingTalkClient();
        var service = CreateService(talk, directory);

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest
            {
                Subject = "Projektabstimmung",
                Attendees = ["a.schmidt@firma.test", "kunde@extern.test"],
            },
            CancellationToken.None);

        Assert.Equal(["a.schmidt@firma.test"], response.Invitations.InvitedAsUsers);
        Assert.Equal(["kunde@extern.test"], response.Invitations.InvitedAsGuests);
        Assert.Empty(response.Invitations.Failed);

        Assert.Equal(
            [("a.schmidt", TalkParticipantSource.Users), ("kunde@extern.test", TalkParticipantSource.Emails)],
            talk.AddedParticipants);
    }

    [Fact]
    public async Task Ignores_duplicates_and_entries_that_are_not_addresses()
    {
        // Outlook recipient lists can carry unresolved display names and the same
        // person twice under different capitalisation.
        var talk = new RecordingTalkClient();
        var service = CreateService(talk, new FakeUserDirectory());

        await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest
            {
                Subject = "Besprechung",
                Attendees = ["kunde@extern.test", "KUNDE@extern.test", "Unaufgelöster Name", "  ", ""],
            },
            CancellationToken.None);

        Assert.Single(talk.AddedParticipants);
    }

    [Fact]
    public async Task Never_invites_the_organizer_to_their_own_room()
    {
        // Verified against a live instance: Nextcloud's account lookup never returns the
        // searching user, so without this the organizer falls through to the guest path
        // and Talk mails them an invitation to the meeting they just created.
        var talk = new RecordingTalkClient();
        var service = CreateService(talk, new FakeUserDirectory());

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest
            {
                Subject = "Besprechung",
                OrganizerEmail = "hw.schmidt@firma.test",
                Attendees = ["HW.Schmidt@firma.test", "kunde@extern.test"],
            },
            CancellationToken.None);

        Assert.Equal(["kunde@extern.test"], response.Invitations.InvitedAsGuests);
        Assert.Empty(response.Invitations.Failed);
        Assert.Single(talk.AddedParticipants);
    }

    [Fact]
    public async Task Invites_everyone_when_no_organizer_address_was_supplied()
    {
        var talk = new RecordingTalkClient();
        var service = CreateService(talk, new FakeUserDirectory());

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "Besprechung", Attendees = ["kunde@extern.test"] },
            CancellationToken.None);

        Assert.Single(response.Invitations.InvitedAsGuests);
    }

    [Fact]
    public async Task Reports_attendees_Talk_refused_without_failing_the_meeting()
    {
        var talk = new RecordingTalkClient { RefuseIdentifiersContaining = "gesperrt" };
        var service = CreateService(talk, new FakeUserDirectory());

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest
            {
                Subject = "Besprechung",
                Attendees = ["gut@extern.test", "gesperrt@extern.test"],
            },
            CancellationToken.None);

        Assert.Equal(["gut@extern.test"], response.Invitations.InvitedAsGuests);

        var failure = Assert.Single(response.Invitations.Failed);
        Assert.Equal("gesperrt@extern.test", failure.EmailAddress);
    }

    [Fact]
    public async Task Counts_externals_as_link_participants_not_as_failures_when_guests_are_disabled()
    {
        // The configured outcome must not read as an error: otherwise the organizer is
        // told "could not be invited" for exactly what the instance asked for.
        var talk = new RecordingTalkClient();
        var service = CreateService(
            talk,
            new FakeUserDirectory(),
            options => options.InviteExternalsAsEmailGuests = false);

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "Besprechung", Attendees = ["kunde@extern.test"] },
            CancellationToken.None);

        Assert.Empty(talk.AddedParticipants);
        Assert.Empty(response.Invitations.Failed);
        Assert.Equal(["kunde@extern.test"], response.Invitations.ExternalsViaLink);
    }

    [Fact]
    public async Task Keeps_externals_out_of_the_link_bucket_while_guest_invitations_are_enabled()
    {
        // The configured default: externals become e-mail guests and get their own
        // Talk invitation with a personal guest link.
        var talk = new RecordingTalkClient();
        var service = CreateService(talk, new FakeUserDirectory());

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "Besprechung", Attendees = ["kunde@extern.test"] },
            CancellationToken.None);

        Assert.Equal(["kunde@extern.test"], response.Invitations.InvitedAsGuests);
        Assert.Empty(response.Invitations.ExternalsViaLink);
    }

    [Fact]
    public async Task Skips_the_account_lookup_when_resolution_is_disabled()
    {
        var directory = new FakeUserDirectory { ["a.schmidt@firma.test"] = "a.schmidt" };
        var talk = new RecordingTalkClient();

        var service = CreateService(
            talk,
            directory,
            options => options.ResolveAttendeesToAccounts = false);

        var response = await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "Besprechung", Attendees = ["a.schmidt@firma.test"] },
            CancellationToken.None);

        Assert.Equal(0, directory.LookupCount);
        Assert.Equal(["a.schmidt@firma.test"], response.Invitations.InvitedAsGuests);
    }

    [Fact]
    public async Task Passes_the_meeting_start_on_as_the_lobby_deadline()
    {
        var start = DateTimeOffset.UtcNow.AddDays(1);
        var talk = new RecordingTalkClient();
        var service = CreateService(talk, new FakeUserDirectory());

        await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "Besprechung", Start = start, End = start.AddHours(1) },
            CancellationToken.None);

        Assert.Equal(start, talk.LastRoomRequest!.LobbyUntil);
    }

    [Fact]
    public async Task Leaves_the_lobby_alone_when_it_is_switched_off()
    {
        var talk = new RecordingTalkClient();
        var service = CreateService(
            talk,
            new FakeUserDirectory(),
            options => options.EnableLobbyUntilStart = false);

        await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "Besprechung", Start = DateTimeOffset.UtcNow.AddDays(1) },
            CancellationToken.None);

        Assert.Null(talk.LastRoomRequest!.LobbyUntil);
    }

    [Fact]
    public async Task Falls_back_to_a_generic_name_for_an_appointment_without_a_subject()
    {
        var talk = new RecordingTalkClient();
        var service = CreateService(talk, new FakeUserDirectory());

        await service.CreateAsync(
            Credentials,
            new CreateMeetingRequest { Subject = "   " },
            CancellationToken.None);

        Assert.Equal("Besprechung", talk.LastRoomRequest!.Name);
    }

    private static MeetingService CreateService(
        ITalkClient talk,
        IUserDirectory directory,
        Action<NextcloudOptions>? configure = null)
    {
        var options = new NextcloudOptions { BaseUrl = "https://cloud.example.test" };
        configure?.Invoke(options);

        return new MeetingService(
            talk, directory, Options.Create(options), NullLogger<MeetingService>.Instance);
    }

    private sealed class RecordingTalkClient : ITalkClient
    {
        public List<(string Identifier, string Source)> AddedParticipants { get; } = [];

        public CreateTalkRoomRequest? LastRoomRequest { get; private set; }

        /// <summary>Attendees whose identifier contains this are rejected by Talk.</summary>
        public string? RefuseIdentifiersContaining { get; init; }

        public Task<TalkRoom> CreateRoomAsync(
            NextcloudCredentials credentials,
            CreateTalkRoomRequest request,
            CancellationToken cancellationToken)
        {
            LastRoomRequest = request;
            return Task.FromResult(new TalkRoom { Token = "room-token", DisplayName = request.Name });
        }

        public Task<ParticipantResult> AddParticipantAsync(
            NextcloudCredentials credentials,
            string roomToken,
            string identifier,
            string source,
            CancellationToken cancellationToken)
        {
            if (RefuseIdentifiersContaining is { } refused && identifier.Contains(refused, StringComparison.Ordinal))
            {
                return Task.FromResult(new ParticipantResult(identifier, source, false, "Abgelehnt."));
            }

            AddedParticipants.Add((identifier, source));
            return Task.FromResult(new ParticipantResult(identifier, source, true));
        }

        public Task SetDescriptionAsync(
            NextcloudCredentials credentials, string roomToken, string description, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<bool> DeleteRoomAsync(
            NextcloudCredentials credentials, string roomToken, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task SetLobbyAsync(
            NextcloudCredentials credentials,
            string roomToken,
            TalkLobbyState state,
            DateTimeOffset? resetAt,
            CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeUserDirectory : IUserDirectory
    {
        private readonly Dictionary<string, string> _accounts = new(StringComparer.OrdinalIgnoreCase);

        public int LookupCount { get; private set; }

        public string this[string email]
        {
            set => _accounts[email] = value;
        }

        public Task<string?> ResolveUserIdAsync(
            NextcloudCredentials credentials,
            string emailAddress,
            CancellationToken cancellationToken)
        {
            LookupCount++;
            return Task.FromResult(_accounts.GetValueOrDefault(emailAddress));
        }
    }
}

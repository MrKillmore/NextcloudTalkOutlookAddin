using Microsoft.Extensions.Logging.Abstractions;
using NextcloudTalk.Api.Ocs;
using NextcloudTalk.Api.Talk;
using NextcloudTalk.Api.Tests.Fakes;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class UserDirectoryTests
{
    private static readonly NextcloudCredentials Credentials = new("m.mustermann", "app-password");

    [Fact]
    public async Task Resolves_an_account_when_the_address_matches_exactly()
    {
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, """
            [{"id":"a.schmidt","label":"Anna Schmidt","source":"users","shareWithDisplayNameUnique":"a.schmidt@firma.test"}]
            """);

        var directory = CreateDirectory(handler);

        var userId = await directory.ResolveUserIdAsync(
            Credentials, "a.schmidt@firma.test", CancellationToken.None);

        Assert.Equal("a.schmidt", userId);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/ocs/v2.php/core/autocomplete/get", request.Uri.AbsolutePath);

        // Only regular user accounts - share type 0. Unescaped so the assertion does
        // not depend on how Uri chooses to encode the brackets.
        var query = Uri.UnescapeDataString(request.Uri.Query);
        Assert.Contains("shareTypes[]=0", query);
        Assert.Contains("search=a.schmidt@firma.test", query);
    }

    [Fact]
    public async Task Ignores_a_substring_match_on_a_display_name()
    {
        // Nextcloud's autocomplete also matches parts of display names. Treating that
        // as a hit would invite the wrong colleague, so only exact matches count.
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, """
            [{"id":"b.mueller","label":"Bernd Müller","source":"users","shareWithDisplayNameUnique":"b.mueller@firma.test"}]
            """);

        var directory = CreateDirectory(handler);

        var userId = await directory.ResolveUserIdAsync(
            Credentials, "mueller@extern.test", CancellationToken.None);

        Assert.Null(userId);
    }

    [Fact]
    public async Task Returns_nothing_when_the_address_maps_to_several_accounts()
    {
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, """
            [{"id":"a.schmidt","label":"Anna Schmidt","source":"users","shareWithDisplayNameUnique":"team@firma.test"},
             {"id":"c.schmidt","label":"Carl Schmidt","source":"users","shareWithDisplayNameUnique":"team@firma.test"}]
            """);

        var directory = CreateDirectory(handler);

        var userId = await directory.ResolveUserIdAsync(Credentials, "team@firma.test", CancellationToken.None);

        Assert.Null(userId);
    }

    [Fact]
    public async Task Ignores_results_that_are_not_user_accounts()
    {
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, """
            [{"id":"team@firma.test","label":"team@firma.test","source":"emails"}]
            """);

        var directory = CreateDirectory(handler);

        var userId = await directory.ResolveUserIdAsync(Credentials, "team@firma.test", CancellationToken.None);

        Assert.Null(userId);
    }

    [Fact]
    public async Task Falls_back_to_no_match_when_the_lookup_itself_fails()
    {
        // A broken lookup should downgrade the attendee to an e-mail guest, not fail
        // the whole meeting.
        var handler = new StubHttpMessageHandler().RespondWithOcs(500, "[]", message: "Internal Server Error");

        var directory = CreateDirectory(handler);

        var userId = await directory.ResolveUserIdAsync(Credentials, "a.schmidt@firma.test", CancellationToken.None);

        Assert.Null(userId);
    }

    [Fact]
    public async Task Propagates_an_expired_app_password()
    {
        var handler = new StubHttpMessageHandler().RespondWithOcs(401, "[]", message: "Not logged in");

        var directory = CreateDirectory(handler);

        var exception = await Assert.ThrowsAsync<NextcloudException>(() =>
            directory.ResolveUserIdAsync(Credentials, "a.schmidt@firma.test", CancellationToken.None));

        Assert.Equal(NextcloudErrorKind.Unauthenticated, exception.Kind);
    }

    private static NextcloudUserDirectory CreateDirectory(StubHttpMessageHandler handler) =>
        new(new StubHttpClientFactory(handler), NullLogger<NextcloudUserDirectory>.Instance);
}

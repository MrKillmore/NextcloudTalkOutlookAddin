using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Auth;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;
using NextcloudTalk.Api.Tests.Fakes;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class LoginFlowServiceTests
{
    private const string StartResponse = """
        {"poll":{"token":"poll-token","endpoint":"https://cloud.example.test/login/v2/poll"},
         "login":"https://cloud.example.test/login/flow?token=abc"}
        """;

    [Fact]
    public async Task StartAsync_returns_the_browser_login_url()
    {
        var handler = new StubHttpMessageHandler().RespondWithJson(HttpStatusCode.OK, StartResponse);
        var (service, _) = CreateService(handler);

        var pending = await service.StartAsync(CancellationToken.None);

        Assert.Equal("https://cloud.example.test/login/flow?token=abc", pending.LoginUrl);
        Assert.NotEmpty(pending.LoginId);
        Assert.True(pending.ExpiresAt > DateTimeOffset.UtcNow);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/index.php/login/v2", request.Uri.AbsolutePath);

        // Login Flow v2 is started anonymously - sending credentials here would be wrong.
        Assert.Null(request.BasicAuthParameter);
    }

    [Fact]
    public async Task StartAsync_rejects_a_poll_endpoint_on_a_foreign_host()
    {
        // The poll endpoint is a URL we are told to call server-side. Pinning it to the
        // configured instance keeps a manipulated response from aiming us elsewhere.
        var handler = new StubHttpMessageHandler().RespondWithJson(HttpStatusCode.OK, """
            {"poll":{"token":"poll-token","endpoint":"https://attacker.example/login/v2/poll"},
             "login":"https://cloud.example.test/login/flow?token=abc"}
            """);

        var (service, _) = CreateService(handler);

        var exception = await Assert.ThrowsAsync<NextcloudException>(
            () => service.StartAsync(CancellationToken.None));

        Assert.Contains("attacker.example", exception.Message);
    }

    [Fact]
    public async Task StartAsync_rejects_an_incomplete_response()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithJson(HttpStatusCode.OK, """{"login":"https://cloud.example.test/login/flow"}""");

        var (service, _) = CreateService(handler);

        var exception = await Assert.ThrowsAsync<NextcloudException>(
            () => service.StartAsync(CancellationToken.None));

        Assert.Equal(NextcloudErrorKind.ServerError, exception.Kind);
    }

    [Fact]
    public async Task StartAsync_reports_an_unreachable_Nextcloud_as_a_server_error()
    {
        // Login Flow endpoints are plain JSON and bypass the OCS client, so their
        // transport errors have to be translated here - otherwise first-time setup
        // against a wrong BaseUrl produces a bare 500 with no explanation.
        var handler = new ThrowingHttpMessageHandler(
            new HttpRequestException("No such host is known."));

        var service = new LoginFlowService(
            new StubHttpClientFactory(handler),
            new InMemoryCredentialStore(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new NextcloudOptions { BaseUrl = "https://cloud.example.test" }),
            Options.Create(new AddInOptions { AllowedOrigins = ["https://localhost:3000"] }),
            NullLogger<LoginFlowService>.Instance);

        var exception = await Assert.ThrowsAsync<NextcloudException>(
            () => service.StartAsync(CancellationToken.None));

        Assert.Equal(NextcloudErrorKind.ServerError, exception.Kind);
        Assert.Contains("nicht erreichbar", exception.Message);
    }

    [Fact]
    public async Task PollAsync_treats_404_as_still_waiting_for_the_user()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithJson(HttpStatusCode.OK, StartResponse)
            .RespondWithStatus(HttpStatusCode.NotFound);

        var (service, _) = CreateService(handler);
        var pending = await service.StartAsync(CancellationToken.None);

        var result = await service.PollAsync(pending.LoginId, CancellationToken.None);

        Assert.Equal(LoginStatus.Pending, result.Status);
        Assert.Null(result.CredentialHandle);
    }

    [Fact]
    public async Task PollAsync_stores_the_app_password_and_hands_back_only_a_handle()
    {
        var handler = new StubHttpMessageHandler()
            .RespondWithJson(HttpStatusCode.OK, StartResponse)
            .RespondWithJson(HttpStatusCode.OK, """
                {"server":"https://cloud.example.test","loginName":"m.mustermann","appPassword":"secret-app-password"}
                """);

        var (service, store) = CreateService(handler);
        var pending = await service.StartAsync(CancellationToken.None);

        var result = await service.PollAsync(pending.LoginId, CancellationToken.None);

        Assert.Equal(LoginStatus.Completed, result.Status);
        Assert.Equal("m.mustermann", result.LoginName);
        Assert.NotNull(result.CredentialHandle);

        // The app password must stay on the server side.
        Assert.DoesNotContain("secret-app-password", result.CredentialHandle);

        var stored = await store.GetAsync(result.CredentialHandle!, CancellationToken.None);
        Assert.Equal("secret-app-password", stored!.AppPassword);
    }

    [Fact]
    public async Task PollAsync_reports_an_unknown_login_as_expired()
    {
        var handler = new StubHttpMessageHandler();
        var (service, _) = CreateService(handler);

        var result = await service.PollAsync("does-not-exist", CancellationToken.None);

        Assert.Equal(LoginStatus.Expired, result.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PollAsync_cannot_be_replayed_after_success()
    {
        // Nextcloud delivers the credentials exactly once, so a second poll must not
        // look like a fresh success.
        var handler = new StubHttpMessageHandler()
            .RespondWithJson(HttpStatusCode.OK, StartResponse)
            .RespondWithJson(HttpStatusCode.OK, """
                {"server":"https://cloud.example.test","loginName":"m.mustermann","appPassword":"secret"}
                """);

        var (service, _) = CreateService(handler);
        var pending = await service.StartAsync(CancellationToken.None);

        await service.PollAsync(pending.LoginId, CancellationToken.None);
        var second = await service.PollAsync(pending.LoginId, CancellationToken.None);

        Assert.Equal(LoginStatus.Expired, second.Status);
    }

    [Fact]
    public async Task SignOutAsync_revokes_the_app_password_in_Nextcloud()
    {
        var handler = new StubHttpMessageHandler().RespondWithOcs(200, "[]");
        var (service, store) = CreateService(handler);

        var handle = await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret"), CancellationToken.None);

        await service.SignOutAsync(handle, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("/ocs/v2.php/core/apppassword", request.Uri.AbsolutePath);

        Assert.Null(await store.GetAsync(handle, CancellationToken.None));
    }

    [Fact]
    public async Task SignOutAsync_forgets_the_handle_even_if_Nextcloud_is_unreachable()
    {
        // The user asked to be signed out; that has to hold locally regardless.
        var handler = new StubHttpMessageHandler().RespondWithOcs(500, "[]", message: "boom");
        var (service, store) = CreateService(handler);

        var handle = await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret"), CancellationToken.None);

        await service.SignOutAsync(handle, CancellationToken.None);

        Assert.Null(await store.GetAsync(handle, CancellationToken.None));
    }

    private static (LoginFlowService Service, InMemoryCredentialStore Store) CreateService(
        StubHttpMessageHandler handler)
    {
        var store = new InMemoryCredentialStore();

        var service = new LoginFlowService(
            new StubHttpClientFactory(handler),
            store,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new NextcloudOptions { BaseUrl = "https://cloud.example.test" }),
            Options.Create(new AddInOptions { AllowedOrigins = ["https://localhost:3000"] }),
            NullLogger<LoginFlowService>.Instance);

        return (service, store);
    }
}

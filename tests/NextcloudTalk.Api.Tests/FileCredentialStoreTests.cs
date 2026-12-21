using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Auth;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;
using NextcloudTalk.Api.Tests.Fakes;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class FileCredentialStoreTests
{
    [Fact]
    public async Task Round_trips_credentials_through_a_handle()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);

        var handle = await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret"), CancellationToken.None);
        var loaded = await store.GetAsync(handle, CancellationToken.None);

        Assert.Equal("m.mustermann", loaded!.LoginName);
        Assert.Equal("secret", loaded.AppPassword);
    }

    [Fact]
    public async Task Handles_are_unguessable_and_unique()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);

        var credentials = new NextcloudCredentials("m.mustermann", "secret");
        var first = await store.SaveAsync(credentials, CancellationToken.None);
        var second = await store.SaveAsync(credentials, CancellationToken.None);

        Assert.NotEqual(first, second);

        // 32 random bytes, base64url-encoded without padding.
        Assert.Equal(43, first.Length);
    }

    [Fact]
    public async Task Does_not_write_the_app_password_in_clear_text()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);

        await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret-app-password"), CancellationToken.None);

        foreach (var file in Directory.GetFiles(directory.Path, "*", SearchOption.AllDirectories))
        {
            var content = await File.ReadAllTextAsync(file);
            Assert.DoesNotContain("secret-app-password", content);
        }
    }

    [Theory]
    [InlineData("../../../etc/passwd")]
    [InlineData("..\\..\\windows\\system32")]
    [InlineData("handle/with/slashes")]
    [InlineData("handle.with.dots")]
    [InlineData("short")]
    [InlineData("")]
    public async Task Rejects_handles_it_could_not_have_issued(string handle)
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);

        Assert.Null(await store.GetAsync(handle, CancellationToken.None));

        // Deleting a malformed handle must be a no-op rather than touching the filesystem.
        await store.DeleteAsync(handle, CancellationToken.None);
    }

    [Fact]
    public async Task Forgets_a_deleted_handle()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);

        var handle = await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret"), CancellationToken.None);
        await store.DeleteAsync(handle, CancellationToken.None);

        Assert.Null(await store.GetAsync(handle, CancellationToken.None));
    }

    [Fact]
    public async Task Discards_credentials_that_can_no_longer_be_decrypted()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);

        var handle = await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret"), CancellationToken.None);

        // Simulates rotated or lost Data Protection keys: the payload is unreadable.
        var file = Directory.GetFiles(Path.Combine(directory.Path, "credentials")).Single();
        await File.WriteAllBytesAsync(file, [1, 2, 3, 4, 5]);

        Assert.Null(await store.GetAsync(handle, CancellationToken.None));

        // The unusable file is cleaned up instead of being hit on every request.
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Expires_credentials_that_have_been_idle_too_long()
    {
        using var directory = new TemporaryDirectory();
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero));

        var store = CreateStore(directory, clock, idleDays: 30);
        var handle = await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret"), CancellationToken.None);

        clock.Advance(TimeSpan.FromDays(31));

        Assert.Null(await store.GetAsync(handle, CancellationToken.None));

        // The expired credential is removed rather than re-checked on every request.
        Assert.Empty(Directory.GetFiles(Path.Combine(directory.Path, "credentials")));
    }

    [Fact]
    public async Task Keeps_credentials_alive_while_they_are_being_used()
    {
        using var directory = new TemporaryDirectory();
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero));

        var store = CreateStore(directory, clock, idleDays: 30);
        var handle = await store.SaveAsync(new NextcloudCredentials("m.mustermann", "secret"), CancellationToken.None);

        // Used every three weeks: never idle for the full 30 days, so it must survive
        // well past the idle window in absolute time.
        for (var i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromDays(21));
            Assert.NotNull(await store.GetAsync(handle, CancellationToken.None));
        }
    }

    private static FileCredentialStore CreateStore(
        TemporaryDirectory directory,
        TimeProvider? timeProvider = null,
        int idleDays = 180) => new(
        new ReversibleDataProtectionProvider(),
        Options.Create(new AddInOptions
        {
            AllowedOrigins = ["https://localhost:3000"],
            CredentialStorePath = "credentials",
            CredentialIdleDays = idleDays,
        }),
        new TestHostEnvironment(directory.Path),
        timeProvider ?? TimeProvider.System,
        NullLogger<FileCredentialStore>.Instance);
}

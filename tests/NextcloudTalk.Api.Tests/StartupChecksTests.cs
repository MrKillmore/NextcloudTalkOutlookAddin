using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Tests.Fakes;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class StartupChecksTests
{
    [Fact]
    public void Accepts_directories_that_can_be_written_to()
    {
        using var directory = new TemporaryDirectory();

        var options = new AddInOptions
        {
            PublicBaseUrl = "https://addin.example.de",
            CredentialStorePath = Path.Combine(directory.Path, "credentials"),
            DataProtectionKeyPath = Path.Combine(directory.Path, "keys"),
        };

        StartupChecks.VerifyWritableDirectories(
            options, new TestHostEnvironment(directory.Path), NullLogger.Instance);

        Assert.True(Directory.Exists(options.CredentialStorePath));
        Assert.True(Directory.Exists(options.DataProtectionKeyPath));
    }

    [Fact]
    public void Resolves_relative_paths_against_the_content_root()
    {
        using var directory = new TemporaryDirectory();

        var options = new AddInOptions
        {
            PublicBaseUrl = "https://addin.example.de",
            CredentialStorePath = "App_Data/credentials",
            DataProtectionKeyPath = "App_Data/keys",
        };

        StartupChecks.VerifyWritableDirectories(
            options, new TestHostEnvironment(directory.Path), NullLogger.Instance);

        Assert.True(Directory.Exists(Path.Combine(directory.Path, "App_Data", "credentials")));
    }

    [Fact]
    public void Accepts_a_working_data_protection_setup()
    {
        StartupChecks.VerifyDataProtection(new ReversibleDataProtectionProvider(), NullLogger.Instance);
    }

    [Fact]
    public void Explains_the_way_out_when_data_protection_cannot_encrypt()
    {
        // Genau der Fall im IIS: DPAPI gegen ein Benutzerprofil, das die Identität des
        // App-Pools nicht hat. Ohne diese Prüfung fällt es erst beim Anmelden auf -
        // dort, wo der Benutzer es sieht und niemand es einordnen kann.
        var exception = Assert.Throws<InvalidOperationException>(() =>
            StartupChecks.VerifyDataProtection(new FailingDataProtectionProvider(), NullLogger.Instance));

        Assert.Contains("Zugangsdaten", exception.Message);
        Assert.Contains("App-Pool", exception.Message);
        Assert.Contains("Schlüsselordner", exception.Message);
        Assert.IsType<CryptographicException>(exception.InnerException);
    }

    [Fact]
    public void Names_the_setting_the_path_and_the_way_out_when_writing_fails()
    {
        // Die Meldung ist der eigentliche Zweck: Im IIS scheitert genau das, weil die
        // Anwendungsidentität des App-Pools lesen, aber nicht schreiben darf - und der
        // Aufrufer sähe sonst nur einen nackten 500.
        var options = new AddInOptions
        {
            PublicBaseUrl = "https://addin.example.de",
            CredentialStorePath = @"\\?\Q:\gibt-es-nicht\credentials",
            DataProtectionKeyPath = @"\\?\Q:\gibt-es-nicht\keys",
        };

        using var directory = new TemporaryDirectory();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            StartupChecks.VerifyWritableDirectories(
                options, new TestHostEnvironment(directory.Path), NullLogger.Instance));

        Assert.Contains(nameof(AddInOptions.CredentialStorePath), exception.Message);
        Assert.Contains("gibt-es-nicht", exception.Message);
        Assert.Contains("icacls", exception.Message);
    }
}

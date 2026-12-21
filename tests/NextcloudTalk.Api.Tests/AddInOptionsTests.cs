using NextcloudTalk.Api.Configuration;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class AddInOptionsTests
{
    [Fact]
    public void Falls_back_to_the_public_base_url_when_no_origin_is_configured()
    {
        // Der Normalfall: Add-in und API teilen sich eine Adresse, und die steht
        // ohnehin schon in PublicBaseUrl. Sie ein zweites Mal einzutragen wäre eine
        // Quelle für Abweichungen.
        var options = new AddInOptions { PublicBaseUrl = "https://addin.example.de" };

        Assert.Equal(["https://addin.example.de"], options.EffectiveAllowedOrigins);
    }

    [Fact]
    public void Prefers_explicitly_configured_origins()
    {
        // Liegen die Dateien woanders als die API, muss der abweichende Ursprung
        // gewinnen - sonst wäre die Einstellung wirkungslos.
        var options = new AddInOptions
        {
            PublicBaseUrl = "https://api.example.de",
            AllowedOrigins = ["https://dateien.example.de"],
        };

        Assert.Equal(["https://dateien.example.de"], options.EffectiveAllowedOrigins);
    }

    [Theory]
    [InlineData("https://addin.example.de/")]
    [InlineData("https://addin.example.de//")]
    public void Strips_trailing_slashes_from_the_base_url(string configured)
    {
        // Ein Ursprung mit Schrägstrich am Ende passt auf keinen Browser-Origin und
        // ließe CORS stumm fehlschlagen.
        var options = new AddInOptions { PublicBaseUrl = configured };

        Assert.Equal(["https://addin.example.de"], options.EffectiveAllowedOrigins);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Yields_nothing_when_neither_is_configured(string? configured)
    {
        // Damit die Startprüfung anschlägt, statt dass der Dienst läuft und jeder
        // Aufruf des Add-ins am Browser scheitert.
        var options = new AddInOptions { PublicBaseUrl = configured };

        Assert.Empty(options.EffectiveAllowedOrigins);
    }
}

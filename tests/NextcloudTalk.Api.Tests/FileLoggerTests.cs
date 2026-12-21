using Microsoft.Extensions.Logging;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Tests.Fakes;
using Xunit;

namespace NextcloudTalk.Api.Tests;

public sealed class FileLoggerTests
{
    [Fact]
    public void Writes_entries_into_a_file_named_after_the_day()
    {
        using var verzeichnis = new TemporaryDirectory();

        using (var provider = new FileLoggerProvider(verzeichnis.Path, LogLevel.Information, 14))
        {
            provider.CreateLogger("Test").LogInformation("Eine Meldung");
        }

        var datei = Directory.GetFiles(verzeichnis.Path, "nextcloudtalk-*.log").Single();
        Assert.Contains(DateTime.Now.ToString("yyyy-MM-dd"), Path.GetFileName(datei));
        Assert.Contains("Eine Meldung", File.ReadAllText(datei));
    }

    [Fact]
    public void Records_the_exception_including_its_stack_trace()
    {
        // Der Aufrufer bekommt nur Typ und Meldung; in der Datei muss stehen, welche
        // Zeile tatsächlich brach - sonst ist das Protokoll zur Fehlersuche wertlos.
        using var verzeichnis = new TemporaryDirectory();

        using (var provider = new FileLoggerProvider(verzeichnis.Path, LogLevel.Information, 14))
        {
            Exception gefangen;
            try { throw new InvalidOperationException("Etwas ging schief"); }
            catch (Exception ex) { gefangen = ex; }

            provider.CreateLogger("Test").LogError(gefangen, "Fehlgeschlagen");
        }

        var inhalt = File.ReadAllText(Directory.GetFiles(verzeichnis.Path).Single());
        Assert.Contains("Etwas ging schief", inhalt);
        Assert.Contains(nameof(Records_the_exception_including_its_stack_trace), inhalt);
    }

    [Fact]
    public void Deletes_log_files_older_than_the_retention_period()
    {
        using var verzeichnis = new TemporaryDirectory();

        var alt    = Path.Combine(verzeichnis.Path, $"nextcloudtalk-{DateTime.Now.AddDays(-30):yyyy-MM-dd}.log");
        var grenze = Path.Combine(verzeichnis.Path, $"nextcloudtalk-{DateTime.Now.AddDays(-3):yyyy-MM-dd}.log");
        var fremd  = Path.Combine(verzeichnis.Path, "andere-datei.txt");

        foreach (var d in new[] { alt, grenze, fremd }) { File.WriteAllText(d, "x"); }

        using (new FileLoggerProvider(verzeichnis.Path, LogLevel.Information, 14)) { }

        Assert.False(File.Exists(alt), "Die 30 Tage alte Datei hätte entfernt werden müssen.");
        Assert.True(File.Exists(grenze), "Die 3 Tage alte Datei liegt innerhalb der Frist.");
        Assert.True(File.Exists(fremd), "Fremde Dateien im Ordner dürfen nicht angetastet werden.");
    }

    [Fact]
    public void Keeps_everything_when_retention_is_switched_off()
    {
        using var verzeichnis = new TemporaryDirectory();

        var uralt = Path.Combine(verzeichnis.Path, $"nextcloudtalk-{DateTime.Now.AddDays(-900):yyyy-MM-dd}.log");
        File.WriteAllText(uralt, "x");

        using (new FileLoggerProvider(verzeichnis.Path, LogLevel.Information, 0)) { }

        Assert.True(File.Exists(uralt));
    }

    [Fact]
    public void Ignores_entries_below_the_configured_level()
    {
        using var verzeichnis = new TemporaryDirectory();

        using (var provider = new FileLoggerProvider(verzeichnis.Path, LogLevel.Warning, 14))
        {
            var logger = provider.CreateLogger("Test");
            logger.LogInformation("unwichtig");
            logger.LogWarning("wichtig");
        }

        var inhalt = File.ReadAllText(Directory.GetFiles(verzeichnis.Path).Single());
        Assert.DoesNotContain("unwichtig", inhalt);
        Assert.Contains("wichtig", inhalt);
    }
}

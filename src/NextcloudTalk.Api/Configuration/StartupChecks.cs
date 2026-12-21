using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace NextcloudTalk.Api.Configuration;

/// <summary>
/// Prüft beim Start, ob die Ablageorte beschreibbar sind und Data Protection
/// arbeitsfähig ist.
/// </summary>
/// <remarks>
/// Ohne diese Prüfung scheitert erst der Credential-Store beim ersten Request, und
/// zwar im Konstruktor - der Aufrufer sieht dann einen nackten HTTP 500, während die
/// eigentliche Ursache nur im Ereignisprotokoll steht. Bei einer Bereitstellung im
/// IIS ist genau das der wahrscheinlichste Fehler: Die Anwendungsidentität des
/// App-Pools darf lesen, aber nicht schreiben.
/// </remarks>
internal static class StartupChecks
{
    public static void VerifyWritableDirectories(AddInOptions options, IHostEnvironment environment, ILogger logger)
    {
        foreach (var (name, configured) in new[]
                 {
                     (nameof(AddInOptions.CredentialStorePath), options.CredentialStorePath),
                     (nameof(AddInOptions.DataProtectionKeyPath), options.DataProtectionKeyPath),
                 })
        {
            var path = Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(environment.ContentRootPath, configured);

            VerifyWritable(path, name, logger);
        }
    }

    /// <summary>
    /// Prüft, ob sich überhaupt etwas ver- und wieder entschlüsseln lässt.
    /// </summary>
    /// <remarks>
    /// Data Protection meldet Fehlkonfigurationen nicht beim Einrichten, sondern erst
    /// beim ersten echten Schutzvorgang - also mitten in der Anmeldung eines
    /// Benutzers. Der häufigste Fall im IIS: DPAPI ohne
    /// <c>protectToLocalMachine</c>, während die Identität des App-Pools kein
    /// Benutzerprofil hat. Ein Probelauf beim Start verlegt das an eine Stelle, an
    /// der es jemand sieht.
    /// </remarks>
    public static void VerifyDataProtection(IDataProtectionProvider provider, ILogger logger)
    {
        const string Probe = "Funktionsprüfung";

        try
        {
            var protector = provider.CreateProtector("NextcloudTalk.Api.Startup");
            var zurueck = protector.Unprotect(protector.Protect(Probe));

            if (zurueck != Probe)
            {
                throw new InvalidOperationException(
                    "Data Protection lieferte beim Entschlüsseln einen anderen Wert zurück als hineingegeben.");
            }

            logger.LogInformation("Data Protection ist einsatzbereit.");
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException)
        {
            throw new InvalidOperationException(
                "Data Protection kann nicht verschlüsseln, deshalb lassen sich keine Zugangsdaten " +
                $"speichern ({ex.GetType().Name}: {ex.Message}). Im IIS ist die häufigste Ursache, dass " +
                "die Schlüssel gegen ein Benutzerprofil geschützt werden sollen, die Identität des " +
                "App-Pools aber keines hat. Abhilfe: den Schlüsselordner leeren, damit er mit der " +
                "aktuellen Einstellung neu aufgebaut wird - bereits gespeicherte Anmeldungen gehen " +
                "dabei verloren und müssen erneuert werden.",
                ex);
        }
    }

    private static void VerifyWritable(string path, string settingName, ILogger logger)
    {
        try
        {
            Directory.CreateDirectory(path);

            // Anlegen allein beweist nichts: Das Verzeichnis kann schon existieren,
            // ohne dass wir hineinschreiben dürfen. Also tatsächlich schreiben.
            var probe = Path.Combine(path, $".schreibtest-{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);

            logger.LogInformation("Ablage {Setting} ist beschreibbar: {Path}", settingName, path);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            var identity = Environment.UserName;

            throw new InvalidOperationException(
                $"'{AddInOptions.SectionName}:{settingName}' verweist auf '{path}', " +
                $"dort kann der Dienst aber nicht schreiben ({ex.GetType().Name}: {ex.Message}). " +
                $"Der Dienst läuft als '{identity}'. Im IIS ist das die Anwendungsidentität des " +
                $"App-Pools; ihr Schreibrecht wird so vergeben:\r\n" +
                $"    icacls \"{path}\" /grant \"IIS AppPool\\<App-Pool-Name>:(OI)(CI)M\" /T",
                ex);
        }
    }
}

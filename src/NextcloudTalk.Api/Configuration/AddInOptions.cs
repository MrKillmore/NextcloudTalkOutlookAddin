using System.ComponentModel.DataAnnotations;

namespace NextcloudTalk.Api.Configuration;

/// <summary>
/// Settings for the service itself rather than for Nextcloud.
/// </summary>
public sealed class AddInOptions
{
    public const string SectionName = "AddIn";

    /// <summary>
    /// Öffentliche Basis-URL, unter der das Add-in erreichbar ist.
    /// </summary>
    /// <remarks>
    /// Die maßgebliche Stelle für die Adresse des Add-ins. Manifest und config.js
    /// können selbst keine Konfiguration lesen - Office-Manifeste erlauben keine
    /// Variablen - deshalb überträgt <c>tools/apply-addin-url.ps1</c> den Wert von
    /// hier in beide Dateien. Geändert wird er nur an dieser Stelle.
    /// </remarks>
    public string? PublicBaseUrl { get; set; }

    /// <summary>
    /// Origins allowed to call this API - the HTTPS origin the taskpane files are
    /// served from. The add-in runs in a browser control, so CORS applies.
    /// </summary>
    /// <remarks>
    /// Leer lassen, solange Add-in und API dieselbe Adresse teilen: dann wird
    /// <see cref="PublicBaseUrl"/> verwendet. Nur wenn die Dateien woanders liegen
    /// als die API, muss hier etwas stehen.
    /// </remarks>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>
    /// Die tatsächlich erlaubten Ursprünge: ausdrücklich konfigurierte, sonst die
    /// öffentliche Basis-URL.
    /// </summary>
    public string[] EffectiveAllowedOrigins =>
        AllowedOrigins.Length > 0
            ? AllowedOrigins
            : (string.IsNullOrWhiteSpace(PublicBaseUrl) ? [] : [PublicBaseUrl.TrimEnd('/')]);

    /// <summary>
    /// Optional path to the add-in's static files (the <c>AddIn</c> folder). When set,
    /// this service also serves the taskpane and command pages, so manifest and API
    /// share one origin and no separate web server is needed.
    /// </summary>
    /// <remarks>
    /// Meant for development and sideloading. In production the files belong on the
    /// internal IIS or nginx that already terminates TLS; leave this empty there.
    /// </remarks>
    public string? ServeAddInFilesFrom { get; set; }

    /// <summary>
    /// Directory holding the encrypted app passwords. Must survive restarts and be
    /// readable only by the service account.
    /// </summary>
    [Required]
    public string CredentialStorePath { get; set; } = "App_Data/credentials";

    /// <summary>
    /// Directory for the ASP.NET Data Protection keys used to encrypt stored app
    /// passwords. Losing these keys invalidates every stored credential, which
    /// forces all users through the login flow again.
    /// </summary>
    [Required]
    public string DataProtectionKeyPath { get; set; } = "App_Data/keys";

    /// <summary>
    /// How long a pending login (Login Flow v2) may stay open. Nextcloud itself
    /// expires the poll token after 20 minutes.
    /// </summary>
    [Range(1, 20)]
    public int LoginTimeoutMinutes { get; set; } = 10;

    /// <summary>
    /// Idle lifetime of a stored credential. After this long without use the app
    /// password is revoked and the user logs in again.
    /// </summary>
    [Range(1, 3650)]
    public int CredentialIdleDays { get; set; } = 180;

    /// <summary>
    /// Wie lange Protokolldateien aufbewahrt werden. Ältere werden beim Start
    /// gelöscht; 0 schaltet das Aufräumen ab.
    /// </summary>
    [Range(0, 365)]
    public int LogRetentionDays { get; set; } = 14;
}

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;
using NextcloudTalk.Api;
using NextcloudTalk.Api.Auth;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Endpoints;
using NextcloudTalk.Api.Meetings;
using NextcloudTalk.Api.Talk;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<NextcloudOptions>()
    .Bind(builder.Configuration.GetSection(NextcloudOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(
        options => Uri.TryCreate(options.NormalizedBaseUrl, UriKind.Absolute, out var uri) &&
                   uri.Scheme is "https" or "http",
        $"'{NextcloudOptions.SectionName}:{nameof(NextcloudOptions.BaseUrl)}' muss eine absolute URL sein.")
    .ValidateOnStart();

builder.Services
    .AddOptions<AddInOptions>()
    .Bind(builder.Configuration.GetSection(AddInOptions.SectionName))
    .ValidateDataAnnotations()
    // Ohne erlaubten Ursprung blockiert der Browser jeden Aufruf des Add-ins, ohne
    // dass im Dienst etwas zu sehen wäre. Lieber beim Start abbrechen.
    .Validate(
        options => options.EffectiveAllowedOrigins.Length > 0,
        $"'{AddInOptions.SectionName}:{nameof(AddInOptions.PublicBaseUrl)}' muss gesetzt sein " +
        $"(oder ersatzweise '{AddInOptions.SectionName}:{nameof(AddInOptions.AllowedOrigins)}').")
    .Validate(
        options => string.IsNullOrWhiteSpace(options.PublicBaseUrl) ||
                   (Uri.TryCreate(options.PublicBaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == "https"),
        $"'{AddInOptions.SectionName}:{nameof(AddInOptions.PublicBaseUrl)}' muss eine absolute https-URL sein - " +
        "Outlook lädt Add-in-Ressourcen ausschließlich über HTTPS.")
    .ValidateOnStart();

var addInOptions = builder.Configuration.GetSection(AddInOptions.SectionName).Get<AddInOptions>()
                   ?? new AddInOptions();
var nextcloudOptions = builder.Configuration.GetSection(NextcloudOptions.SectionName).Get<NextcloudOptions>()
                       ?? new NextcloudOptions();

// App passwords are encrypted at rest. Persisting the keys to disk means a service
// restart does not log every user out; losing this directory does.
var dataProtection = builder.Services
    .AddDataProtection()
    .PersistKeysToFileSystem(ResolveDirectory(builder.Environment, addInOptions.DataProtectionKeyPath))
    .SetApplicationName("NextcloudTalk.Api");

if (OperatingSystem.IsWindows())
{
    // Sonst liegen die Schlüssel, die jedes gespeicherte App-Passwort schützen, im
    // Klartext auf der Platte. DPAPI bindet sie an diese Maschine - der
    // Schlüsselordner ist damit nicht übertragbar, was so gewollt ist: Eine
    // Wiederherstellung auf einem anderen Host zwingt alle Benutzer zum erneuten
    // Verbinden.
    //
    // protectToLocalMachine ist hier zwingend. Ohne diesen Schalter verschlüsselt
    // DPAPI gegen das Benutzerprofil des Dienstkontos, und die virtuelle Identität
    // eines IIS-App-Pools hat keines. Das Speichern der Zugangsdaten scheitert dann
    // mit "CryptographicException: Error occurred during a cryptographic operation",
    // und zwar erst beim Anmelden - nicht beim Start.
    dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
}

builder.Services.AddMemoryCache();

builder.Services.AddHttpClient(NextcloudOptions.HttpClientName, client =>
{
    client.BaseAddress = new Uri(nextcloudOptions.NormalizedBaseUrl + "/");
    client.Timeout = TimeSpan.FromSeconds(nextcloudOptions.RequestTimeoutSeconds);

    // Nextcloud shows the User-Agent as the application name on the Login Flow grant
    // screen and in the user's list of app passwords, so make it recognisable.
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Outlook-Nextcloud-Talk-AddIn/1.0");
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ICredentialStore, FileCredentialStore>();
builder.Services.AddScoped<ILoginFlowService, LoginFlowService>();
builder.Services.AddScoped<ITalkClient, TalkClient>();
builder.Services.AddScoped<IUserDirectory, NextcloudUserDirectory>();
builder.Services.AddScoped<IMeetingService, MeetingService>();

builder.Services.AddProblemDetails();

// Reihenfolge zählt: Der erste Handler, der zuständig ist, gewinnt. Der zweite fängt
// alles Übrige, damit kein Fehler als nackter 500 beim Benutzer ankommt.
builder.Services.AddExceptionHandler<NextcloudExceptionHandler>();
builder.Services.AddExceptionHandler<UnhandledExceptionHandler>();

// Hinter dem IIS gibt es keine Konsole - ohne Datei ist das Protokoll verloren.
builder.Logging.AddProvider(new FileLoggerProvider(
    ResolveDirectory(builder.Environment, Path.Combine(addInOptions.CredentialStorePath, "..", "logs")).FullName,
    builder.Configuration.GetValue("Logging:LogLevel:Default", LogLevel.Information),
    addInOptions.LogRetentionDays));

// The taskpane runs in a browser control on its own origin, so CORS applies. The
// credential handle travels in a custom header, which makes it a preflighted request.
builder.Services.AddCors(options => options.AddPolicy(
    AddInCors.PolicyName,
    policy => policy
        .WithOrigins(addInOptions.EffectiveAllowedOrigins)
        .WithHeaders("Content-Type", SessionContext.HandleHeaderName)
        .WithMethods("GET", "POST", "DELETE")));

var app = builder.Build();

// Vor allem anderen: Kann der Dienst überhaupt dort schreiben, wo die Zugangsdaten
// hin sollen? Sonst liefe er scheinbar normal an und jeder Aufruf, der den
// Credential-Store berührt, endete in einem nackten 500.
StartupChecks.VerifyWritableDirectories(addInOptions, app.Environment, app.Logger);
StartupChecks.VerifyDataProtection(app.Services.GetRequiredService<IDataProtectionProvider>(), app.Logger);

// Terminating TLS at IIS or nginx is the expected on-premises setup; without this the
// app sees plain HTTP and generates wrong absolute URLs.
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
});

app.UseExceptionHandler();
app.UseCors(AddInCors.PolicyName);

// Serving the add-in files from here as well removes the need for a second web
// server during development and sideloading - manifest, taskpane and API then share
// one origin, so CORS does not even come into play.
if (!string.IsNullOrWhiteSpace(addInOptions.ServeAddInFilesFrom))
{
    var addInRoot = Path.IsPathRooted(addInOptions.ServeAddInFilesFrom)
        ? addInOptions.ServeAddInFilesFrom
        : Path.Combine(builder.Environment.ContentRootPath, addInOptions.ServeAddInFilesFrom);

    if (Directory.Exists(addInRoot))
    {
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Path.GetFullPath(addInRoot)),
            ServeUnknownFileTypes = false,
        });

        app.Logger.LogInformation("Add-in-Dateien werden aus {Path} ausgeliefert.", addInRoot);
    }
    else
    {
        // Misconfiguration would otherwise show up as a silent 404 in Outlook, where
        // it is far harder to diagnose than here.
        app.Logger.LogWarning(
            "'{Section}:{Key}' zeigt auf '{Path}', dort liegt aber kein Verzeichnis. " +
            "Die Add-in-Dateien werden nicht ausgeliefert.",
            AddInOptions.SectionName, nameof(AddInOptions.ServeAddInFilesFrom), addInRoot);
    }
}
else
{
    // Stillschweigend keine Dateien auszuliefern ist der Zustand, den ein
    // 'dotnet publish' herbeiführt: Es überschreibt appsettings.json mit der
    // Fassung aus dem Repository, in der die Einstellung leer ist. Die API
    // antwortet dann weiter, aber jede Seite des Add-ins liefert 404.
    app.Logger.LogInformation(
        "'{Section}:{Key}' ist nicht gesetzt - die Add-in-Dateien müssen von einem " +
        "anderen Webserver ausgeliefert werden. Ist das nicht beabsichtigt, gehört " +
        "die Einstellung in eine appsettings.Production.json, die kein Rollout überschreibt.",
        AddInOptions.SectionName, nameof(AddInOptions.ServeAddInFilesFrom));
}

app.MapLoginEndpoints();
app.MapMeetingEndpoints();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .WithName("Health");

app.Run();

static DirectoryInfo ResolveDirectory(IHostEnvironment environment, string configuredPath)
{
    var path = Path.IsPathRooted(configuredPath)
        ? configuredPath
        : Path.Combine(environment.ContentRootPath, configuredPath);

    return Directory.CreateDirectory(path);
}

internal static class AddInCors
{
    public const string PolicyName = "AddInPolicy";
}

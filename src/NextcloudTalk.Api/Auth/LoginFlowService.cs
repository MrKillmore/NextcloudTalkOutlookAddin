using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Auth;

internal sealed class LoginFlowService : ILoginFlowService
{
    private const string StartPath = "index.php/login/v2";
    private const string AppPasswordPath = "ocs/v2.php/core/apppassword";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ICredentialStore _credentialStore;
    private readonly IMemoryCache _pendingLogins;
    private readonly NextcloudOptions _nextcloud;
    private readonly AddInOptions _addIn;
    private readonly ILogger<LoginFlowService> _logger;

    public LoginFlowService(
        IHttpClientFactory httpClientFactory,
        ICredentialStore credentialStore,
        IMemoryCache pendingLogins,
        IOptions<NextcloudOptions> nextcloud,
        IOptions<AddInOptions> addIn,
        ILogger<LoginFlowService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _credentialStore = credentialStore;
        _pendingLogins = pendingLogins;
        _nextcloud = nextcloud.Value;
        _addIn = addIn.Value;
        _logger = logger;
    }

    public async Task<PendingLogin> StartAsync(CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(NextcloudOptions.HttpClientName);

        // Anonymous POST with an empty body - no auth, no OCS header. Nextcloud shows
        // the client's User-Agent to the user as the app name on the grant screen;
        // it is set on the named HttpClient.
        using var response = await PostAsync(client, StartPath, content: null, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new NextcloudException(
                NextcloudException.KindFor((int)response.StatusCode),
                $"Nextcloud hat den Anmeldevorgang abgelehnt (Status {(int)response.StatusCode}).",
                response.StatusCode);
        }

        var start = await response.Content.ReadFromJsonAsync<LoginFlowStartResponse>(cancellationToken)
            ?? throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                "Nextcloud hat auf den Anmeldevorgang leer geantwortet.");

        if (string.IsNullOrWhiteSpace(start.Login) ||
            string.IsNullOrWhiteSpace(start.Poll?.Token) ||
            string.IsNullOrWhiteSpace(start.Poll?.Endpoint))
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                "Die Antwort von Nextcloud zum Anmeldevorgang war unvollständig.");
        }

        // The poll endpoint is a URL we get told to call. Pin it to the configured
        // instance so a manipulated response cannot aim us at a foreign host.
        var pollEndpoint = EnsureSameHostAsConfigured(start.Poll.Endpoint, "Poll-Endpunkt");
        var loginUrl = EnsureSameHostAsConfigured(start.Login, "Anmelde-URL");

        var loginId = GenerateLoginId();
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(_addIn.LoginTimeoutMinutes);

        _pendingLogins.Set(
            PendingLoginKey(loginId),
            new PendingLoginState(start.Poll.Token, pollEndpoint),
            expiresAt);

        _logger.LogInformation("Anmeldevorgang {LoginId} gestartet.", loginId);

        return new PendingLogin(loginId, loginUrl, expiresAt);
    }

    public async Task<LoginPollResult> PollAsync(string loginId, CancellationToken cancellationToken)
    {
        if (!_pendingLogins.TryGetValue(PendingLoginKey(loginId), out PendingLoginState? state) || state is null)
        {
            return new LoginPollResult(LoginStatus.Expired);
        }

        var client = _httpClientFactory.CreateClient(NextcloudOptions.HttpClientName);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["token"] = state.PollToken,
        });

        using var response = await PostAsync(client, state.PollEndpoint, content, cancellationToken);

        // 404 is the documented "not finished yet" answer, not an error.
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new LoginPollResult(LoginStatus.Pending);
        }

        if (!response.IsSuccessStatusCode)
        {
            // Nextcloud answers a used or expired poll token with an error. Either way
            // this login is over; the add-in has to start a new one.
            _pendingLogins.Remove(PendingLoginKey(loginId));
            _logger.LogWarning(
                "Anmeldevorgang {LoginId} abgebrochen (Status {StatusCode}).",
                loginId, (int)response.StatusCode);

            return new LoginPollResult(LoginStatus.Expired);
        }

        var poll = await response.Content.ReadFromJsonAsync<LoginFlowPollResponse>(cancellationToken);

        if (string.IsNullOrWhiteSpace(poll?.LoginName) || string.IsNullOrWhiteSpace(poll.AppPassword))
        {
            _pendingLogins.Remove(PendingLoginKey(loginId));
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                "Nextcloud hat die Anmeldung bestätigt, aber keine Zugangsdaten geliefert.");
        }

        // Nextcloud delivers the credentials exactly once, so the pending login is
        // spent whether or not storing succeeds.
        _pendingLogins.Remove(PendingLoginKey(loginId));

        var credentials = new NextcloudCredentials(poll.LoginName, poll.AppPassword);
        var handle = await _credentialStore.SaveAsync(credentials, cancellationToken);

        _logger.LogInformation(
            "Anmeldevorgang {LoginId} für {LoginName} abgeschlossen.", loginId, poll.LoginName);

        return new LoginPollResult(LoginStatus.Completed, handle, poll.LoginName);
    }

    public async Task SignOutAsync(string credentialHandle, CancellationToken cancellationToken)
    {
        var credentials = await _credentialStore.GetAsync(credentialHandle, cancellationToken);

        // Drop the handle first: the user asked to be signed out, and that must hold
        // even if Nextcloud is unreachable right now.
        await _credentialStore.DeleteAsync(credentialHandle, cancellationToken);

        if (credentials is null)
        {
            return;
        }

        try
        {
            var ocs = new OcsClient(_httpClientFactory.CreateClient(NextcloudOptions.HttpClientName));
            await ocs.SendAsync(
                HttpMethod.Delete, AppPasswordPath, credentials, form: null, cancellationToken);

            _logger.LogInformation("App-Passwort für {LoginName} widerrufen.", credentials.LoginName);
        }
        catch (NextcloudException ex)
        {
            _logger.LogWarning(
                "App-Passwort für {LoginName} konnte nicht widerrufen werden: {Reason}. " +
                "Der Benutzer kann es in Nextcloud unter Einstellungen > Sicherheit entfernen.",
                credentials.LoginName, ex.Message);
        }
    }

    /// <summary>
    /// Rejects URLs that do not point at the configured Nextcloud instance. Both URLs
    /// in the start response are attacker-influenceable if the instance is
    /// impersonated, and one of them we fetch server-side.
    /// </summary>
    private string EnsureSameHostAsConfigured(string url, string what)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var candidate))
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError, $"{what} von Nextcloud ist keine gültige URL.");
        }

        if (!Uri.TryCreate(_nextcloud.NormalizedBaseUrl, UriKind.Absolute, out var configured))
        {
            throw new InvalidOperationException(
                $"'{NextcloudOptions.SectionName}:{nameof(NextcloudOptions.BaseUrl)}' ist keine gültige URL.");
        }

        var sameHost =
            string.Equals(candidate.Host, configured.Host, StringComparison.OrdinalIgnoreCase) &&
            candidate.Port == configured.Port &&
            string.Equals(candidate.Scheme, configured.Scheme, StringComparison.OrdinalIgnoreCase);

        if (!sameHost)
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                $"{what} verweist auf '{candidate.Host}' statt auf die konfigurierte Nextcloud-Instanz.");
        }

        return candidate.ToString();
    }

    /// <summary>
    /// The Login Flow endpoints are plain JSON rather than OCS, so they bypass
    /// <see cref="OcsClient"/> - and with it its transport error handling. Without this
    /// wrapper an unreachable Nextcloud surfaces as an unhandled exception and the user
    /// gets a bare 500 during first-time setup, which is exactly when a wrong BaseUrl
    /// is most likely.
    /// </summary>
    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client,
        string url,
        HttpContent? content,
        CancellationToken cancellationToken)
    {
        try
        {
            return await client.PostAsync(url, content, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                $"Nextcloud ist nicht erreichbar: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                $"Zeitüberschreitung bei der Anfrage an Nextcloud: {ex.Message}");
        }
    }

    private static string PendingLoginKey(string loginId) => $"login:{loginId}";

    private static string GenerateLoginId() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    private sealed record PendingLoginState(string PollToken, string PollEndpoint);
}

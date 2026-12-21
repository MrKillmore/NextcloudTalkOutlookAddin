using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace NextcloudTalk.Api.Ocs;

/// <summary>
/// Thin transport for Nextcloud's OCS API: adds the headers Nextcloud requires,
/// unwraps the OCS envelope and turns failures into <see cref="NextcloudException"/>.
/// </summary>
internal sealed class OcsClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public OcsClient(HttpClient http) => _http = http;

    /// <summary>
    /// Sends a form-encoded OCS request and deserializes the payload.
    /// Nextcloud's OCS endpoints take <c>application/x-www-form-urlencoded</c>
    /// parameters, not JSON bodies.
    /// </summary>
    public async Task<T> SendAsync<T>(
        HttpMethod method,
        string relativeUrl,
        NextcloudCredentials credentials,
        IReadOnlyDictionary<string, string>? form = null,
        CancellationToken cancellationToken = default)
    {
        var data = await SendCoreAsync(method, relativeUrl, credentials, form, cancellationToken);

        if (data is not { } payload)
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                "Nextcloud meldete Erfolg, lieferte aber keine Daten.");
        }

        try
        {
            return payload.Deserialize<T>(JsonOptions)
                ?? throw new NextcloudException(
                    NextcloudErrorKind.ServerError,
                    "Nextcloud lieferte einen leeren Datensatz.");
        }
        catch (JsonException ex)
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                $"Die Daten von Nextcloud hatten ein unerwartetes Format: {ex.Message}");
        }
    }

    /// <summary>
    /// Sends a request whose answer carries no payload. Several OCS endpoints - DELETE
    /// among them - reply with <c>"data": null</c> on success, so demanding a payload
    /// would turn every successful call into an error.
    /// </summary>
    public async Task SendAsync(
        HttpMethod method,
        string relativeUrl,
        NextcloudCredentials credentials,
        IReadOnlyDictionary<string, string>? form = null,
        CancellationToken cancellationToken = default) =>
        await SendCoreAsync(method, relativeUrl, credentials, form, cancellationToken);

    private async Task<JsonElement?> SendCoreAsync(
        HttpMethod method,
        string relativeUrl,
        NextcloudCredentials credentials,
        IReadOnlyDictionary<string, string>? form,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, relativeUrl);

        // Without this header Nextcloud answers with a CSRF error instead of data.
        request.Headers.Add("OCS-APIRequest", "true");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Authorization = credentials.ToAuthenticationHeader();

        if (form is { Count: > 0 })
        {
            request.Content = new FormUrlEncodedContent(form);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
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

        using (response)
        {
            return await ReadEnvelopeAsync(response, cancellationToken);
        }
    }

    /// <summary>
    /// Validates the OCS envelope and returns the raw payload, which may be absent.
    /// </summary>
    private static async Task<JsonElement?> ReadEnvelopeAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        // A non-JSON body means we never reached the OCS layer: a reverse proxy error
        // page or an HTML login redirect. The status code is all we can report.
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not ("application/json" or "text/json"))
        {
            throw new NextcloudException(
                NextcloudException.KindFor((int)response.StatusCode),
                $"Nextcloud antwortete mit Status {(int)response.StatusCode} und dem " +
                $"unerwarteten Inhaltstyp '{mediaType ?? "unbekannt"}'.",
                response.StatusCode);
        }

        OcsEnvelope? envelope;
        try
        {
            envelope = await response.Content.ReadFromJsonAsync<OcsEnvelope>(JsonOptions, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                $"Antwort von Nextcloud konnte nicht gelesen werden: {ex.Message}",
                response.StatusCode);
        }


        var meta = envelope?.Ocs?.Meta;
        if (meta is null)
        {
            throw new NextcloudException(
                NextcloudErrorKind.ServerError,
                $"Antwort von Nextcloud enthielt keinen OCS-Umschlag (Status {(int)response.StatusCode}).",
                response.StatusCode);
        }

        // Status first, payload second. On errors Nextcloud replaces the payload with
        // an empty array, which would not deserialize into the success type.
        if (meta.StatusCode is < 200 or >= 300)
        {
            throw new NextcloudException(
                NextcloudException.KindFor(meta.StatusCode),
                DescribeFailure(meta),
                response.StatusCode);
        }

        return envelope!.Ocs!.Data;
    }

    private static string DescribeFailure(OcsMeta meta)
    {
        var detail = string.IsNullOrWhiteSpace(meta.Message) ? null : meta.Message;

        return meta.StatusCode switch
        {
            401 or 403 => detail
                ?? "Die Anmeldung bei Nextcloud wurde abgelehnt. Bitte neu anmelden.",
            404 => detail
                ?? "Die angefragte Ressource existiert in Nextcloud nicht.",
            _ => $"Nextcloud meldete Fehler {meta.StatusCode}" +
                 (detail is null ? "." : $": {detail}"),
        };
    }
}

/// <summary>
/// Login name plus app password, as handed out by Nextcloud's Login Flow v2.
/// </summary>
public sealed record NextcloudCredentials(string LoginName, string AppPassword)
{
    internal AuthenticationHeaderValue ToAuthenticationHeader() => new(
        "Basic",
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{LoginName}:{AppPassword}")));
}

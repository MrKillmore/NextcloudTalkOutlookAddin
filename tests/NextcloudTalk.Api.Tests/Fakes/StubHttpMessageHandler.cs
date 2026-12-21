using System.Net;
using System.Text;

namespace NextcloudTalk.Api.Tests.Fakes;

/// <summary>
/// Answers requests from a queue of canned responses and records what was sent, so
/// tests can assert on the exact OCS calls made.
/// </summary>
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new();

    public List<RecordedRequest> Requests { get; } = [];

    public StubHttpMessageHandler RespondWithJson(HttpStatusCode statusCode, string json)
    {
        _responses.Enqueue(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });

        return this;
    }

    /// <summary>Responds with an OCS envelope around <paramref name="dataJson"/>.</summary>
    public StubHttpMessageHandler RespondWithOcs(int statusCode, string dataJson, string? message = null)
    {
        // Built by concatenation rather than interpolation: the envelope ends in a run
        // of closing braces that fights with raw-string interpolation delimiters.
        var json = "{\"ocs\":{\"meta\":{\"status\":\"ok\",\"statuscode\":" + statusCode +
                   ",\"message\":\"" + (message ?? "OK") + "\"},\"data\":" + dataJson + "}}";

        // OCS v2 mirrors the OCS status code onto the HTTP status code.
        return RespondWithJson((HttpStatusCode)statusCode, json);
    }

    public StubHttpMessageHandler RespondWith(HttpStatusCode statusCode, string body, string contentType)
    {
        _responses.Enqueue(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType),
        });

        return this;
    }

    public StubHttpMessageHandler RespondWithStatus(HttpStatusCode statusCode)
    {
        _responses.Enqueue(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json"),
        });

        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken);

        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!,
            body,
            request.Headers.Authorization?.Parameter,
            request.Headers.Contains("OCS-APIRequest")));

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException(
                $"Unerwarteter Aufruf: {request.Method} {request.RequestUri}");
        }

        return _responses.Dequeue()(request);
    }

    internal sealed record RecordedRequest(
        HttpMethod Method,
        Uri Uri,
        string? Body,
        string? BasicAuthParameter,
        bool HasOcsHeader);
}

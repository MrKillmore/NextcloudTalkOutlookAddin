using System.Text.Json;
using System.Text.Json.Serialization;

namespace NextcloudTalk.Api.Ocs;

/// <summary>
/// Nextcloud wraps every OCS response in a fixed envelope:
/// <c>{ "ocs": { "meta": { ... }, "data": ... } }</c>.
/// </summary>
/// <remarks>
/// <c>data</c> stays an undeserialized <see cref="JsonElement"/> on purpose. On errors
/// Nextcloud sends <c>"data":[]</c> - an empty PHP array - no matter what the endpoint
/// returns on success. Deserializing it straight into the success type would throw and
/// hide the real status, so the status is read first and the payload only afterwards.
/// </remarks>
internal sealed class OcsEnvelope
{
    [JsonPropertyName("ocs")]
    public OcsBody? Ocs { get; init; }
}

internal sealed class OcsBody
{
    [JsonPropertyName("meta")]
    public OcsMeta? Meta { get; init; }

    [JsonPropertyName("data")]
    public JsonElement? Data { get; init; }
}

internal sealed class OcsMeta
{
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("statuscode")]
    public int StatusCode { get; init; }

    [JsonPropertyName("message")]
    public string? Message { get; init; }
}

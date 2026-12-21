using System.Text.Json.Serialization;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Talk;

/// <summary>
/// Resolves accounts through Nextcloud's core autocomplete endpoint. That endpoint is
/// available to ordinary users (unlike the provisioning API, which needs admin rights)
/// and honours the instance's user-enumeration settings.
/// </summary>
internal sealed class NextcloudUserDirectory : IUserDirectory
{
    private const string AutocompletePath = "ocs/v2.php/core/autocomplete/get";

    /// <summary>Share type 0 - regular users. Groups and e-mail shares are not wanted here.</summary>
    private const string ShareTypeUser = "0";

    private readonly OcsClient _ocs;
    private readonly ILogger<NextcloudUserDirectory> _logger;

    public NextcloudUserDirectory(
        IHttpClientFactory httpClientFactory,
        ILogger<NextcloudUserDirectory> logger)
    {
        _ocs = new OcsClient(httpClientFactory.CreateClient(NextcloudOptions.HttpClientName));
        _logger = logger;
    }

    public async Task<string?> ResolveUserIdAsync(
        NextcloudCredentials credentials,
        string emailAddress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(emailAddress))
        {
            return null;
        }

        // Deliberately without itemType/itemId: both are optional and only select a
        // result sorter. Passing itemType=call without a room token made Nextcloud 34
        // answer with OCS 996 (internal server error) - it tries to load the room the
        // sorter refers to. We rank nothing, we only want exact matches.
        var query = $"?search={Uri.EscapeDataString(emailAddress)}" +
                    $"&shareTypes[]={ShareTypeUser}&limit=10";

        List<AutocompleteEntry> candidates;
        try
        {
            candidates = await _ocs.SendAsync<List<AutocompleteEntry>>(
                HttpMethod.Get, AutocompletePath + query, credentials, form: null, cancellationToken);
        }
        catch (NextcloudException ex) when (ex.Kind != NextcloudErrorKind.Unauthenticated)
        {
            // Not being able to resolve is not fatal: the attendee becomes an e-mail
            // guest instead. Only an expired credential needs to reach the caller.
            _logger.LogWarning(
                "Nachschlagen von {Email} ist fehlgeschlagen: {Reason}", emailAddress, ex.Message);
            return null;
        }

        // Why an attendee ended up as a guest is the question operations will ask, and
        // it cannot be answered from the outside - so record what Nextcloud offered.
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug(
                "Kontensuche für {Email}: {Count} Kandidat(en) - {Candidates}",
                emailAddress,
                candidates.Count,
                candidates.Count == 0
                    ? "keine"
                    : string.Join(" | ", candidates.Select(c =>
                        $"id={c.Id} source={c.Source} label={c.Label} unique={c.UniqueDisplayName}")));
        }

        // Only an exact match counts. Nextcloud's autocomplete also matches substrings
        // of display names, and inviting the wrong colleague because their name happens
        // to contain part of an address would be far worse than inviting a guest.
        var matches = candidates
            .Where(candidate => candidate.IsUser && candidate.MatchesExactly(emailAddress))
            .Select(candidate => candidate.Id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (matches.Count == 1)
        {
            return matches[0];
        }

        if (matches.Count > 1)
        {
            _logger.LogWarning(
                "{Email} ist mehreren Nextcloud-Konten zugeordnet ({Count}) und wird daher als Gast eingeladen.",
                emailAddress, matches.Count);
        }

        return null;
    }

    private sealed class AutocompleteEntry
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("label")]
        public string? Label { get; init; }

        [JsonPropertyName("source")]
        public string? Source { get; init; }

        /// <summary>
        /// Nextcloud puts the disambiguating value here - typically the e-mail address
        /// when two accounts share a display name.
        /// </summary>
        [JsonPropertyName("shareWithDisplayNameUnique")]
        public string? UniqueDisplayName { get; init; }

        public bool IsUser =>
            !string.IsNullOrWhiteSpace(Id) &&
            string.Equals(Source, TalkParticipantSource.Users, StringComparison.Ordinal);

        public bool MatchesExactly(string emailAddress) =>
            Equals(UniqueDisplayName, emailAddress) ||
            Equals(Id, emailAddress) ||
            Equals(Label, emailAddress);

        private static bool Equals(string? value, string emailAddress) =>
            !string.IsNullOrWhiteSpace(value) &&
            string.Equals(value.Trim(), emailAddress.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

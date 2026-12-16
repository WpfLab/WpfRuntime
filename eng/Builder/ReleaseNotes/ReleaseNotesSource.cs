namespace WpfReorganize.Builder;

internal sealed record ReleaseNotesSource(PullRequestAddress? Address, string? RelayTitle, bool IsRelay, bool HasConflict)
{
    internal static ReleaseNotesSource Resolve(string? body, IReadOnlyList<string> trailers, string title)
    {
        var addresses = new Dictionary<string, PullRequestAddress>(StringComparer.OrdinalIgnoreCase);
        var isRelay = false;
        var trailerPrefix = RelayMarkers.SourcePullRequestKey + ":";
        foreach (var line in (body ?? string.Empty).Split('\n'))
        {
            var text = line.Trim();
            if (text.StartsWith(RelayMarkers.PullRequestMarkerPrefix, StringComparison.Ordinal))
            {
                isRelay = true;
                if (text.EndsWith(RelayMarkers.PullRequestMarkerSuffix, StringComparison.Ordinal))
                {
                    var key = text[RelayMarkers.PullRequestMarkerPrefix.Length..^RelayMarkers.PullRequestMarkerSuffix.Length];
                    Add(ParseKey(key));
                }
            }
            else if (text.StartsWith(trailerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                isRelay = true;
                Add(ParseUrl(text[trailerPrefix.Length..].Trim()));
            }
        }

        foreach (var trailer in trailers)
        {
            isRelay = true;
            Add(ParseUrl(trailer));
        }

        string? relayTitle = null;
        if (title.StartsWith(RelayMarkers.PullRequestTitlePrefix, StringComparison.OrdinalIgnoreCase))
        {
            isRelay = true;
            var text = title[RelayMarkers.PullRequestTitlePrefix.Length..];
            var separator = text.IndexOf(':');
            if (separator > 0)
            {
                Add(ParseKey(text[..separator]));
                var candidate = text[(separator + 1)..].Trim();
                relayTitle = candidate.Length > 0 ? candidate : null;
            }
        }

        return new ReleaseNotesSource(addresses.Count == 1 ? addresses.Values.Single() : null, relayTitle, isRelay, addresses.Count > 1);

        void Add(PullRequestAddress? address)
        {
            if (address is not null)
            {
                addresses.TryAdd(address.SourceKey, address);
            }
        }
    }

    private static PullRequestAddress? ParseKey(string key)
    {
        var separator = key.IndexOf('#');
        if (separator <= 0 || !GitHubRepositoryAddress.TryParseFullName(key[..separator], out var repository))
        {
            return null;
        }

        return ParseUrl($"https://github.com/{repository.FullName}/pull/{key[(separator + 1)..]}");
    }

    private static PullRequestAddress? ParseUrl(string url) =>
        PullRequestAddress.TryParse(url, out var address)
        && string.Equals(address.CanonicalUrl, url, StringComparison.OrdinalIgnoreCase)
            ? address
            : null;
}

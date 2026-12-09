using System.Text;

namespace WpfReorganize.Builder;

internal sealed class ReleaseNotesService(IReleaseNotesGitHubClient github)
{
    internal async Task<ReleaseNotesResult> GenerateAsync
    (
        GitHubRepositoryAddress repository,
        string fromTag,
        string toTag,
        IReadOnlyList<ReleaseCommit> commits,
        CancellationToken cancellationToken
    )
    {
        var entries = new List<ReleaseEntry>();
        var pullRequests = new Dictionary<int, ReleaseEntry>();
        var releaseShas = commits.Select(commit => commit.Sha).ToHashSet();
        foreach (var commit in commits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var associated = await github.GetAssociatedAsync(repository, commit.Sha, cancellationToken).ConfigureAwait(false);
            var included = associated
                .Where(pr => pr.MergeCommit is { } sha && releaseShas.Contains(sha))
                .OrderBy(pr => pr.Address.Number)
                .ToArray();
            // An exact merge SHA is stronger evidence than shared history between pull requests.
            var matches = included.Length <= 1 ? included : included.Where(pr => pr.MergeCommit == commit.Sha).ToArray();
            foreach (var pr in matches)
            {
                if (!pullRequests.TryGetValue(pr.Address.Number, out var entry))
                {
                    entry = new ReleaseEntry(commit, pr);
                    entries.Add(entry);
                    pullRequests.Add(pr.Address.Number, entry);
                }

                entry.SourceTrailers.AddRange(commit.SourceTrailers);
            }

            if (matches.Length == 0)
            {
                entries.Add(new ReleaseEntry(commit, null) { SourceTrailers = [.. commit.SourceTrailers] });
            }
        }

        var markdown = new StringBuilder().AppendLine($"## {BuilderResources.ReleaseNotesHeading}").AppendLine();
        var warnings = new List<string>();
        var sources = new Dictionary<string, ReleasePullRequest?>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pr = entry.PullRequest;
            var title = pr?.Title ?? entry.Commit.Subject;
            var targetLink = pr is not null
                ? Link(pr.Address)
                : $"[{entry.Commit.Sha.Short}]({RepositoryUrl(repository)}/commit/{entry.Commit.Sha})";
            var targetId = pr?.Address.SourceKey ?? entry.Commit.Sha.Short;
            var origin = ReleaseNotesSource.Resolve(pr?.Body, entry.SourceTrailers, title);
            if (origin.Address is { } source)
            {
                if (!sources.TryGetValue(source.SourceKey, out var upstream))
                {
                    upstream = await github.GetSourceAsync(source, cancellationToken).ConfigureAwait(false);
                    sources.Add(source.SourceKey, upstream);
                }

                if (!IsMentionable(upstream?.Login))
                {
                    warnings.Add(string.Format(BuilderResources.ReleaseNotesMissingAuthor, targetId, source.SourceKey));
                }

                title = origin.RelayTitle ?? upstream?.Title ?? title;
                markdown.Append("* ").Append(EscapeTitle(title))
                    .Append(Attribution(upstream?.Login, Link(upstream?.Address ?? source)))
                    .AppendLine($" ({string.Format(BuilderResources.ReleaseNotesRelayedIn, targetLink)})");
                continue;
            }

            if (origin.IsRelay)
            {
                var warning = origin.HasConflict ? BuilderResources.ReleaseNotesSourceConflict : BuilderResources.ReleaseNotesMissingSource;
                warnings.Add(string.Format(warning, targetId));
            }

            markdown.Append("* ").Append(EscapeTitle(origin.RelayTitle ?? title))
                .AppendLine(Attribution(origin.IsRelay ? null : pr?.Login, targetLink));
        }

        if (entries.Count == 0)
        {
            markdown.AppendLine(BuilderResources.ReleaseNotesEmpty);
        }

        var compare = $"{RepositoryUrl(repository)}/compare/{Uri.EscapeDataString(fromTag)}...{Uri.EscapeDataString(toTag)}";
        markdown.AppendLine().AppendLine($"**{BuilderResources.ReleaseNotesChangelog}**: {compare}");
        return new ReleaseNotesResult(markdown.ToString(), warnings);
    }

    private static string Attribution(string? login, string link)
    {
        var location = string.Format(BuilderResources.ReleaseNotesIn, link);
        return IsMentionable(login) ? $" {string.Format(BuilderResources.ReleaseNotesBy, login)} {location}" : $" {location}";
    }

    private static bool IsMentionable(string? login) =>
        !string.IsNullOrEmpty(login) && login.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    private static string Link(PullRequestAddress address) => $"[{address.SourceKey}]({address.CanonicalUrl})";

    private static string RepositoryUrl(GitHubRepositoryAddress address) =>
        $"https://github.com/{Uri.EscapeDataString(address.Owner)}/{Uri.EscapeDataString(address.Repository)}";

    private static string EscapeTitle(string title)
    {
        var result = new StringBuilder(title.Length);
        foreach (var character in title)
        {
            result.Append(character switch
            {
                '\r' or '\n' or '\t' => " ",
                '@' => "&#64;",
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '\\' or '[' or ']' or '*' or '_' or '`' or '~' => $"\\{character}",
                _ => character.ToString(),
            });
        }

        return result.ToString().Trim();
    }

    private sealed record ReleaseEntry(ReleaseCommit Commit, ReleasePullRequest? PullRequest)
    {
        internal List<string> SourceTrailers { get; init; } = [];
    }
}

internal sealed record ReleaseCommit(GitObjectId Sha, string Subject, IReadOnlyList<string> SourceTrailers);

internal sealed record ReleaseNotesResult(string Markdown, IReadOnlyList<string> Warnings);

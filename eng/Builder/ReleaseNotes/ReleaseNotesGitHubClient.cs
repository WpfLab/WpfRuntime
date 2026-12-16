using System.Globalization;
using System.Net;
using Octokit;

namespace WpfReorganize.Builder;

internal sealed class ReleaseNotesGitHubClient(GitHubClient client) : IReleaseNotesGitHubClient
{
    private const string MediaType = "application/vnd.github+json";
    private const int PageSize = 100;

    public async Task<IReadOnlyList<ReleasePullRequest>> GetAssociatedAsync
    (
        GitHubRepositoryAddress repository,
        GitObjectId commit,
        CancellationToken cancellationToken
    )
    {
        var uri = new Uri($"repos/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Repository)}/commits/{commit}/pulls", UriKind.Relative);
        var results = new List<ReleasePullRequest>();
        var parameters = new Dictionary<string, string> { ["per_page"] = PageSize.ToString(CultureInfo.InvariantCulture) };
        for (var page = 1; ; page++)
        {
            parameters["page"] = page.ToString(CultureInfo.InvariantCulture);
            var response = await client.Connection.Get<PullRequest[]>(uri, parameters, MediaType, cancellationToken)
                .ConfigureAwait(false);
            results.AddRange(response.Body.Select(pullRequest => new ReleasePullRequest
            (
                new PullRequestAddress(repository.Owner, repository.Repository, pullRequest.Number),
                pullRequest.Title,
                pullRequest.Body,
                pullRequest.User?.Login,
                pullRequest.MergedAt is not null && GitObjectId.TryParse(pullRequest.MergeCommitSha, out var sha) ? sha : null
            )));
            if (response.Body.Length < PageSize)
            {
                return results;
            }
        }
    }

    public async Task<ReleasePullRequest?> GetSourceAsync(PullRequestAddress source, CancellationToken cancellationToken)
    {
        var uri = new Uri($"repos/{Uri.EscapeDataString(source.Owner)}/{Uri.EscapeDataString(source.Repository)}/pulls/{source.Number}", UriKind.Relative);
        try
        {
            var response = await client.Connection.Get<PullRequest>(uri, null, MediaType, cancellationToken)
                .ConfigureAwait(false);
            var pullRequest = response.Body;
            var address = PullRequestAddress.TryParse(pullRequest.HtmlUrl, out var canonicalAddress) ? canonicalAddress : source;
            return new ReleasePullRequest(address, pullRequest.Title, pullRequest.Body, pullRequest.User?.Login, null);
        }
        catch (ApiException exception) when (exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return null;
        }
    }
}

internal interface IReleaseNotesGitHubClient
{
    Task<IReadOnlyList<ReleasePullRequest>> GetAssociatedAsync
        (GitHubRepositoryAddress repository, GitObjectId commit, CancellationToken cancellationToken);

    Task<ReleasePullRequest?> GetSourceAsync(PullRequestAddress source, CancellationToken cancellationToken);
}

internal sealed record ReleasePullRequest
    (PullRequestAddress Address, string Title, string? Body, string? Login, GitObjectId? MergeCommit);

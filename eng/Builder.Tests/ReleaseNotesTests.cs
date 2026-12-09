using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class ReleaseNotesTests
{
    private const string SourceUrl = "https://github.com/dotnet/wpf/pull/11179";
    private readonly GitHubRepositoryAddress _repository = new("WpfLab", "WpfRuntime");

    [Fact]
    public async Task GenerateAsync_CreditsTheOriginalAuthorAndListsEachTargetPullRequestOnce()
    {
        var patch = Commit('1');
        var merge = Commit('2');
        var relay = Target(16, "[PR relay] dotnet/wpf#11179: Reduce boxing", merge.Sha);
        var client = new StubClient(new() { [patch.Sha] = [relay], [merge.Sha] = [relay] }, "IAmTheCShark");

        var notes = await GenerateAsync(client, patch, merge);

        const string expected = "* Reduce boxing by @IAmTheCShark in [dotnet/wpf#11179](https://github.com/dotnet/wpf/pull/11179) (relayed in [WpfLab/WpfRuntime#16](https://github.com/WpfLab/WpfRuntime/pull/16))";
        Assert.Equal([expected], notes.Markdown.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.StartsWith("* ")));
    }

    [Fact]
    public async Task GenerateAsync_UsesATrailerFromAnEarlierCommitInThePullRequest()
    {
        var patch = Commit('1', SourceUrl);
        var merge = Commit('2');
        var relay = Target(16, "Relay patch", merge.Sha);
        var client = new StubClient(new() { [patch.Sha] = [relay], [merge.Sha] = [relay] }, "IAmTheCShark");

        var notes = await GenerateAsync(client, patch, merge);

        Assert.Contains("by @IAmTheCShark in [dotnet/wpf#11179]", notes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_PreservesLocalPullRequestAttribution()
    {
        var commit = Commit('1');
        var local = Target(25, "Update CI", commit.Sha);
        var client = new StubClient(new() { [commit.Sha] = [local] });

        var notes = await GenerateAsync(client, commit);

        Assert.Contains("* Update CI by @lindexi in [WpfLab/WpfRuntime#25]", notes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_KeepsDirectCommitsAndIgnoresPullRequestsMergedOutsideTheRange()
    {
        var commit = Commit('1');
        var outside = Target(25, "Not released", Commit('2').Sha);
        var client = new StubClient(new() { [commit.Sha] = [outside] });

        var notes = await GenerateAsync(client, commit);

        Assert.Contains($"* Direct change in [{commit.Sha.Short}](https://github.com/WpfLab/WpfRuntime/commit/{commit.Sha})", notes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_KeepsUpstreamLinkWithoutAttributingItToTheRelayAuthor()
    {
        var commit = Commit('1');
        var relay = Target(16, "[PR relay] dotnet/wpf#11179: Reduce boxing", commit.Sha);
        var client = new StubClient(new() { [commit.Sha] = [relay] });

        var notes = await GenerateAsync(client, commit);

        Assert.Contains("* Reduce boxing in [dotnet/wpf#11179]", notes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_WarnsAboutConflictingSourceReferences()
    {
        var commit = Commit('1', "https://github.com/dotnet/wpf/pull/123");
        var relay = Target(16, "[PR relay] dotnet/wpf#11179: Reduce boxing", commit.Sha);
        var client = new StubClient(new() { [commit.Sha] = [relay] });

        var notes = await GenerateAsync(client, commit);

        Assert.Equal("WpfLab/WpfRuntime#16: conflicting upstream pull request references; review attribution manually.", Assert.Single(notes.Warnings));
    }

    [Theory]
    [InlineData("<!-- builder-pr-relay source=dotnet/wpf#11179 -->", "Local title")]
    [InlineData("Source-PR: https://github.com/dotnet/wpf/pull/11179", "Local title")]
    [InlineData(null, "[PR relay] dotnet/wpf#11179: Relay title")]
    public void Resolve_RecognizesExistingRelayFormats(string? body, string title)
    {
        var origin = ReleaseNotesSource.Resolve(body, [], title);

        Assert.Equal(SourceUrl, origin.Address?.CanonicalUrl);
    }

    [Fact]
    public async Task GetReleaseCommitsAsync_UsesAnnotatedTagsAndReadsSourceTrailers()
    {
        using var repository = await GitTestRepository.CreateAsync();
        await repository.CreateTagAsync("1.0.0", repository.BaseSha);
        var sha = await repository.CommitOnTargetMainAsync("relay.txt", "relay", $"Relay patch\n\nSource-PR: {SourceUrl}");
        await repository.CreateTagAsync("1.1.0", sha);
        var git = repository.CreateService();

        var commit = Assert.Single(await git.GetReleaseCommitsAsync(repository.SeedPath, "1.0.0", "1.1.0", CancellationToken.None));

        Assert.Equal(SourceUrl, Assert.Single(commit.SourceTrailers));
    }

    [Fact]
    public async Task GetReleaseCommitsAsync_RejectsReversedTags()
    {
        using var repository = await GitTestRepository.CreateAsync();
        await repository.CreateTagAsync("1.0.0", repository.BaseSha);
        await repository.CreateTagAsync("1.1.0", repository.SourceSha);
        var git = repository.CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            git.GetReleaseCommitsAsync(repository.SeedPath, "1.1.0", "1.0.0", CancellationToken.None));
    }

    private Task<ReleaseNotesResult> GenerateAsync(StubClient client, params ReleaseCommit[] commits) =>
        new ReleaseNotesService(client).GenerateAsync(_repository, "1.0.0", "1.1.0", commits, CancellationToken.None);

    private ReleasePullRequest Target(int number, string title, GitObjectId merge) =>
        new(new PullRequestAddress(_repository.Owner, _repository.Repository, number), title, null, "lindexi", merge);

    private static ReleaseCommit Commit(char hexDigit, params string[] trailers) =>
        new(GitObjectId.Parse(new string(hexDigit, 40)), "Direct change", trailers);

    private sealed class StubClient(Dictionary<GitObjectId, ReleasePullRequest[]> associated, string? sourceLogin = null)
        : IReleaseNotesGitHubClient
    {
        public Task<IReadOnlyList<ReleasePullRequest>> GetAssociatedAsync
            (GitHubRepositoryAddress repository, GitObjectId commit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReleasePullRequest>>(associated[commit]);

        public Task<ReleasePullRequest?> GetSourceAsync(PullRequestAddress source, CancellationToken cancellationToken) =>
            Task.FromResult<ReleasePullRequest?>(sourceLogin is null ? null : new(source, "Upstream title", null, sourceLogin, null));
    }
}

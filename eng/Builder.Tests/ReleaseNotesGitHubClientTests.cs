using System.Net;
using System.Net.Http;
using System.Text;
using Octokit;
using Octokit.Internal;
using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class ReleaseNotesGitHubClientTests
{
    [Fact]
    public async Task GetAssociatedAsync_MapsTheGitHubMergeCommit()
    {
        const string sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        using var transport = new HttpClientAdapter(() => new StubHandler($"/repos/WpfLab/WpfRuntime/commits/{sha}/pulls", $$"""
            [{"number":16,"title":"Relay patch","body":"Source-PR: https://github.com/dotnet/wpf/pull/11179","user":{"login":"lindexi"},"merged_at":"2026-03-11T00:00:00Z","merge_commit_sha":"{{sha}}"}]
            """));
        var client = new ReleaseNotesGitHubClient(new GitHubClient(new Connection(new ProductHeaderValue("BuilderTests"), transport)));

        var matches = await client.GetAssociatedAsync(new("WpfLab", "WpfRuntime"), GitObjectId.Parse(sha), CancellationToken.None);

        Assert.Equal(GitObjectId.Parse(sha), Assert.Single(matches).MergeCommit);
    }

    [Fact]
    public async Task GetSourceAsync_LooksUpTheAuthorEvenWhenTheUpstreamPullRequestWasNotMerged()
    {
        using var transport = new HttpClientAdapter(() => new StubHandler("/repos/dotnet/wpf/pulls/11179", """
            {"number":11179,"title":"Reduce boxing","state":"closed","html_url":"https://github.com/dotnet/wpf/pull/11179","user":{"login":"IAmTheCShark"},"merged_at":null}
            """));
        var client = new ReleaseNotesGitHubClient(new GitHubClient(new Connection(new ProductHeaderValue("BuilderTests"), transport)));

        var source = await client.GetSourceAsync(new("dotnet", "wpf", 11179), CancellationToken.None);

        Assert.Equal("IAmTheCShark", source?.Login);
    }

    private sealed class StubHandler(string path, string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(path, request.RequestUri?.AbsolutePath);
            Assert.Equal(HttpMethod.Get, request.Method);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}

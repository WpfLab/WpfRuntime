using Octokit;
using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class GitHubArtifactCommentTests
{
    private const string HeadSha = "1111111111111111111111111111111111111111";
    private const string TestedSha = "2222222222222222222222222222222222222222";

    [Theory]
    [InlineData("pull_request")]
    [InlineData("pull_request_target")]
    public void WorkflowRunEvent_ReadsTrustedRepositoryAndAssociation(string eventName)
    {
        var eventPath = CreateWorkflowRunEvent(eventName: eventName);
        try
        {
            var workflowEvent = GitHubWorkflowRunEvent.Read(eventPath, "owner/repository");

            Assert.Equal("owner/repository", workflowEvent.Repository.FullName);
            Assert.Equal(42, workflowEvent.RunId);
            Assert.Equal(9, workflowEvent.WorkflowId);
            Assert.Equal(2, workflowEvent.RunAttempt);
            Assert.Equal(eventName, workflowEvent.EventName);
            var association = Assert.Single(workflowEvent.PullRequests);
            Assert.Equal(11781, association.Number);
            Assert.Equal(HeadSha, association.HeadSha.ToString());
            Assert.Equal("main", association.BaseReference);
        }
        finally
        {
            File.Delete(eventPath);
        }
    }

    [Fact]
    public void WorkflowRunEvent_RejectsRepositoryMismatchAndInvalidAssociation()
    {
        var eventPath = CreateWorkflowRunEvent();
        try
        {
            Assert.Throws<InvalidDataException>(() =>
                GitHubWorkflowRunEvent.Read(eventPath, "other/repository"));
        }
        finally
        {
            File.Delete(eventPath);
        }

        var invalidEventPath = CreateWorkflowRunEvent(headSha: "short");
        try
        {
            Assert.Throws<InvalidDataException>(() =>
                GitHubWorkflowRunEvent.Read(invalidEventPath, "owner/repository"));
        }
        finally
        {
            File.Delete(invalidEventPath);
        }
    }

    [Fact]
    public void ArtifactFilter_RequiresExactIdentityAndSortsById()
    {
        var artifacts = new[]
        {
            CreateArtifact(2, $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{TestedSha}-run-42-attempt-2-version-1.0.0.1-test.20260311123456.222222.nupkg"),
            CreateArtifact(1, $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{TestedSha}-run-42-attempt-2-version-1.0.0.1-test.20260311123456.222222.nupkg"),
            CreateArtifact(6, $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{TestedSha}-run-42-attempt-2-version-1.0.0.1-test.20260311123456.222222.snupkg"),
            CreateArtifact(7, $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{TestedSha}-run-42-attempt-2-version-1.0.0.1-test.20260311123456.222222.symbols.zip"),
            CreateArtifact(3, $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{HeadSha}-run-99-attempt-2-version-1.0.0.1-test.20260311123456.111111.nupkg"),
            CreateArtifact(4, $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{HeadSha}-run-42-attempt-2-version-1.0.0.1-test.20260311123456.111111.nupkg", expired: true),
            CreateArtifact(5, $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{HeadSha}-run-42-attempt-2-version-1.0.0.1-test.20260311123456.111111.nupkg", size: 0),
        };

        var filtered = GitHubArtifactCommentFormatter.FilterArtifacts(artifacts, 11781, 42, 2);

        Assert.Equal([1L, 2L, 6L, 7L], filtered.Select(artifact => artifact.Id));
        Assert.All(filtered, artifact => Assert.Equal(TestedSha, artifact.TestedSha.ToString()));
        Assert.All(filtered, artifact => Assert.Equal("1.0.0.1-test.20260311123456.222222", artifact.PackageVersion));
    }

    [Fact]
    public void CommentFormatter_CreatesSuccessfulIdempotentCommentAndEscapesArtifactName()
    {
        var repository = new GitHubRepositoryAddress("owner", "repository");
        var content = GitHubArtifactCommentFormatter.Create(
            repository,
            11781,
            GitObjectId.Parse(HeadSha),
            42,
            2,
            "success",
            [
                new GitHubArtifactCommentItem(
                    7,
                    "package@team[debug].nupkg",
                    1536,
                    DateTime.Parse("2025-02-03T04:05:06Z").ToUniversalTime(),
                    GitObjectId.Parse(TestedSha),
                    "1.0.0.1-test.20260311123456.222222"),
            ]);

        Assert.True(content.HasValidSuccessArtifacts);
        Assert.Equal(TestedSha, content.TestedSha.ToString());
        Assert.Contains("<!-- wpf-nuget-artifacts workflow=build pr=11781 -->", content.Body, StringComparison.Ordinal);
        Assert.Contains("<!-- wpf-nuget-artifacts-run id=42 attempt=2 -->", content.Body, StringComparison.Ordinal);
        Assert.Contains("## WPF NuGet Build", content.Body, StringComparison.Ordinal);
        Assert.Contains("- Result: Succeeded", content.Body, StringComparison.Ordinal);
        Assert.Contains("- Published NuGet: [WpfLab.WpfRuntime 1.0.0.1-test.20260311123456.222222](https://www.nuget.org/packages/WpfLab.WpfRuntime/1.0.0.1-test.20260311123456.222222)", content.Body, StringComparison.Ordinal);
        Assert.Contains($"- NuGet package: [{GitHubArtifactCommentFormatter.EscapeMarkdown("package@team[debug].nupkg")}]", content.Body, StringComparison.Ordinal);
        Assert.Contains("1.5 KiB", content.Body, StringComparison.Ordinal);
        Assert.Contains("actions/runs/42/artifacts/7", content.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("下载需要 GitHub 登录和仓库读取权限", content.Body, StringComparison.Ordinal);
        Assert.True(GitHubArtifactCommentFormatter.TryReadRunIdentity(content.Body, out var runId, out var attempt));
        Assert.Equal(42, runId);
        Assert.Equal(2, attempt);
    }

    [Fact]
    public void CommentFormatter_DistinguishesPackageSymbolPackageAndSymbolsArchive()
    {
        const string artifactName = "WpfLab.WpfRuntime-nupkg-pr-11781-sha-2222222222222222222222222222222222222222-run-42-attempt-2-version-1.0.0";
        var expiresAt = DateTime.Parse("2025-02-03T04:05:06Z").ToUniversalTime();
        var content = GitHubArtifactCommentFormatter.Create(
            new GitHubRepositoryAddress("owner", "repository"),
            11781,
            GitObjectId.Parse(HeadSha),
            42,
            2,
            "success",
            [
                new GitHubArtifactCommentItem(1, $"{artifactName}.nupkg", 1, expiresAt, GitObjectId.Parse(TestedSha), "1.0.0"),
                new GitHubArtifactCommentItem(2, $"{artifactName}.snupkg", 1, expiresAt, GitObjectId.Parse(TestedSha), "1.0.0"),
                new GitHubArtifactCommentItem(3, $"{artifactName}.symbols.zip", 1, expiresAt, GitObjectId.Parse(TestedSha), "1.0.0"),
            ]);

        Assert.Contains($"- NuGet package: [{GitHubArtifactCommentFormatter.EscapeMarkdown($"{artifactName}.nupkg")}]", content.Body, StringComparison.Ordinal);
        Assert.Contains($"- NuGet symbol package: [{GitHubArtifactCommentFormatter.EscapeMarkdown($"{artifactName}.snupkg")}]", content.Body, StringComparison.Ordinal);
        Assert.Contains($"- PDB symbols archive: [{GitHubArtifactCommentFormatter.EscapeMarkdown($"{artifactName}.symbols.zip")}]", content.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void CommentFormatter_RejectsAmbiguousArtifactShaAndOrdersRunAttempts()
    {
        var content = GitHubArtifactCommentFormatter.Create(
            new GitHubRepositoryAddress("owner", "repository"),
            11781,
            GitObjectId.Parse(HeadSha),
            42,
            2,
            "success",
            [
                new GitHubArtifactCommentItem(1, "one", 1, DateTime.UtcNow, GitObjectId.Parse(TestedSha), "1.0.0"),
                new GitHubArtifactCommentItem(2, "two", 1, DateTime.UtcNow, GitObjectId.Parse(HeadSha), "1.0.0"),
            ]);

        Assert.False(content.HasValidSuccessArtifacts);
        Assert.Null(content.TestedSha);
        Assert.Contains("no unique valid nupkg artifact was found", content.Body, StringComparison.Ordinal);
        Assert.True(GitHubArtifactCommentFormatter.CompareRunIdentity(42, 3, 42, 2) > 0);
        Assert.True(GitHubArtifactCommentFormatter.CompareRunIdentity(43, 1, 42, 99) > 0);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1024, "1.0 KiB")]
    [InlineData(1048576, "1.0 MiB")]
    [InlineData(-1, "unknown")]
    public void FormatBytes_UsesBinaryUnits(long value, string expected)
    {
        Assert.Equal(expected, GitHubArtifactCommentFormatter.FormatBytes(value));
    }

    private static Artifact CreateArtifact(long id, string name, bool expired = false, int size = 10) =>
        new(
            id,
            "node",
            name,
            size,
            "https://api.github.com/artifacts/1",
            "https://api.github.com/artifacts/1/zip",
            expired,
            DateTime.UtcNow,
            DateTime.UtcNow,
            DateTime.UtcNow.AddDays(7),
            new ArtifactWorkflowRun());

    private static string CreateWorkflowRunEvent(string headSha = HeadSha, string eventName = "pull_request")
    {
        var path = Path.Join(Path.GetTempPath(), $"builder-workflow-run-{Guid.NewGuid():N}.json");
        File.WriteAllText(
            path,
            $$"""
            {
              "repository": { "full_name": "owner/repository" },
              "workflow_run": {
                "id": 42,
                "workflow_id": 9,
                "run_attempt": 2,
                "event": "{{eventName}}",
                "conclusion": "success",
                "status": "completed",
                "created_at": "2025-02-03T04:05:06Z",
                "repository": { "full_name": "owner/repository" },
                "pull_requests": [
                  {
                    "number": 11781,
                    "head": { "sha": "{{headSha}}" },
                    "base": { "ref": "main" }
                  }
                ]
              }
            }
            """);
        return path;
    }
}

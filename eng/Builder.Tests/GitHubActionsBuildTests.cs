using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class GitHubActionsBuildTests
{
    private const string SourceHeadSha = "1111111111111111111111111111111111111111";
    private const string TrustedSha = "2222222222222222222222222222222222222222";
    private const string TestedSha = "3333333333333333333333333333333333333333";

    [Theory]
    [InlineData("pull_request")]
    [InlineData("pull_request_target")]
    public void PullRequestEvent_CreatesTraceablePackageIdentity(string eventName)
    {
        var eventPath = CreateTemporaryFile(
            $$"""
            {
              "pull_request": {
                "number": 11781,
                "head": { "sha": "{{SourceHeadSha}}" }
              }
            }
            """);
        var repositoryPath = CreateTemporaryRepository();
        try
        {
            var metadata = GitHubActionsBuildMetadata.Read(
                eventPath,
                eventName,
                TrustedSha);
            var identity = GitHubActionsBuildIdentity.Create(
                metadata,
                repositoryPath,
                TestedSha,
                "refs/pull/11781/merge",
                new DateTimeOffset(2026, 3, 11, 12, 34, 56, TimeSpan.Zero),
                runId: 42,
                runAttempt: 3);

            Assert.True(metadata.IsPullRequest);
            Assert.Equal(11781, metadata.PullRequestNumber);
            Assert.Equal(SourceHeadSha, metadata.SourceHeadSha.ToString());
            Assert.Equal("1.0.0.1-test.20260311123456.333333", identity.PackageVersion);
            Assert.Equal(
                Path.GetFullPath(Path.Join(
                    repositoryPath,
                    "eng",
                    "Builder",
                    "bin",
                    "nupkg",
                    "WpfLab.WpfRuntime.1.0.0.1-test.20260311123456.333333.nupkg")),
                identity.PackagePath);
            Assert.Equal(
                Path.GetFullPath(Path.Join(
                    repositoryPath,
                    "eng",
                    "Builder",
                    "bin",
                    "nupkg",
                    "WpfLab.WpfRuntime.1.0.0.1-test.20260311123456.333333.snupkg")),
                identity.SymbolPackagePath);
            Assert.Equal(
                Path.GetFullPath(Path.Join(
                    repositoryPath,
                    "eng",
                    "Builder",
                    "bin",
                    "nupkg",
                    "WpfLab.WpfRuntime.1.0.0.1-test.20260311123456.333333.symbols.zip")),
                identity.AllSymbolsArchivePath);
            Assert.Equal(
                $"WpfLab.WpfRuntime-nupkg-pr-11781-sha-{TestedSha}-run-42-attempt-3-version-1.0.0.1-test.20260311123456.333333",
                identity.ArtifactName);
        }
        finally
        {
            File.Delete(eventPath);
            Directory.Delete(repositoryPath, recursive: true);
        }
    }

    [Fact]
    public void BranchPushEvent_UsesPreviewIdentityAndRejectsPullRequestMetadata()
    {
        var repositoryPath = CreateTemporaryRepository();
        try
        {
            var metadata = GitHubActionsBuildMetadata.Create("push", TrustedSha, null, null);
            var identity = GitHubActionsBuildIdentity.Create(
                metadata,
                repositoryPath,
                TrustedSha,
                "refs/heads/main",
                new DateTimeOffset(2026, 3, 11, 12, 34, 56, TimeSpan.Zero),
                runId: 7,
                runAttempt: 1);

            Assert.False(metadata.IsPullRequest);
            Assert.Equal("1.0.0.1-test.20260311123456.222222", identity.PackageVersion);
            Assert.Equal(
                $"WpfLab.WpfRuntime-nupkg-event-push-sha-{TrustedSha}-run-7-attempt-1-version-1.0.0.1-test.20260311123456.222222",
                identity.ArtifactName);
            Assert.Throws<ArgumentException>(() =>
                GitHubActionsBuildMetadata.Create("push", TrustedSha, 1, SourceHeadSha));
        }
        finally
        {
            Directory.Delete(repositoryPath, recursive: true);
        }
    }

    [Theory]
    [InlineData("refs/tags/1.2.3", "1.2.3")]
    [InlineData("refs/tags/v1.2.3", "1.2.3")]
    [InlineData("refs/tags/1.0.0-alpha.1", "1.0.0-alpha.1")]
    [InlineData("refs/tags/v1.0.0-alpha.1", "1.0.0-alpha.1")]
    public void TagPushEvent_UsesTagAsReleaseVersion(string gitRef, string expectedVersion)
    {
        var metadata = GitHubActionsBuildMetadata.Create("push", TrustedSha, null, null);
        var identity = GitHubActionsBuildIdentity.Create(
            metadata,
            Path.GetTempPath(),
            TrustedSha,
            gitRef,
            DateTimeOffset.UtcNow,
            runId: 7,
            runAttempt: 1);

        Assert.Equal(expectedVersion, identity.PackageVersion);
    }

    [Fact]
    public void PullRequestEvent_RequiresNumberAndFullHeadSha()
    {
        Assert.Throws<ArgumentException>(() =>
            GitHubActionsBuildMetadata.Create("pull_request_target", TrustedSha, null, SourceHeadSha));
        Assert.Throws<ArgumentException>(() =>
            GitHubActionsBuildMetadata.Create("pull_request_target", TrustedSha, 1, "short"));
        Assert.Throws<ArgumentException>(() =>
            GitHubActionsBuildMetadata.Create("schedule", TrustedSha, null, null));
    }

    [Theory]
    [InlineData("origin\thttps://github.com/owner/repository.git (fetch)", false)]
    [InlineData("origin\tgit@github.com:owner/repository.git (fetch)", false)]
    [InlineData("origin\thttps://x-access-token:secret@github.com/owner/repository.git (fetch)", true)]
    [InlineData("origin\thttps://oauth2:secret@github.com/owner/repository.git (fetch)", true)]
    [InlineData("origin\thttps://user@github.com/owner/repository.git (fetch)", true)]
    public void RemoteCredentialDetection_RecognizesEmbeddedGitHubCredentials(
        string remoteOutput,
        bool expected)
    {
        Assert.Equal(expected, GitHubActionsBuildService.ContainsCredentialInRemote(remoteOutput));
    }

    [Fact]
    public void GitHubOutput_WritesOnlyValidatedSingleLineValues()
    {
        var outputPath = Path.Join(Path.GetTempPath(), $"builder-output-{Guid.NewGuid():N}.txt");
        try
        {
            GitHubActionsOutput.Write(
                outputPath,
                new Dictionary<string, string>
                {
                    ["tested-sha"] = TestedSha,
                    ["artifact_name"] = "safe-value",
                });

            var output = File.ReadAllText(outputPath);
            Assert.Contains($"tested-sha={TestedSha}", output, StringComparison.Ordinal);
            Assert.Contains("artifact_name=safe-value", output, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() =>
                GitHubActionsOutput.Write(
                    outputPath,
                    new Dictionary<string, string> { ["unsafe"] = "first\nsecond" }));
            Assert.Throws<ArgumentException>(() =>
                GitHubActionsOutput.Write(
                    outputPath,
                    new Dictionary<string, string> { ["unsafe=name"] = "value" }));
        }
        finally
        {
            File.Delete(outputPath);
        }
    }

    [Fact]
    public void TestedIdentity_RequiresExactEventCommitOrMergeParents()
    {
        var pullRequestMetadata = GitHubActionsBuildMetadata.Create(
            "pull_request_target",
            TrustedSha,
            11781,
            SourceHeadSha);
        GitHubActionsBuildService.ValidateTestedIdentity(
            pullRequestMetadata,
            GitObjectId.Parse(TestedSha),
            [GitObjectId.Parse(TrustedSha), GitObjectId.Parse(SourceHeadSha)]);

        Assert.Throws<InvalidOperationException>(() =>
            GitHubActionsBuildService.ValidateTestedIdentity(
                pullRequestMetadata,
                GitObjectId.Parse(TestedSha),
                [GitObjectId.Parse(SourceHeadSha), GitObjectId.Parse(TrustedSha)]));
        Assert.Throws<InvalidOperationException>(() =>
            GitHubActionsBuildService.ValidateTestedIdentity(
                pullRequestMetadata,
                GitObjectId.Parse(TestedSha),
                [GitObjectId.Parse(TrustedSha), GitObjectId.Parse(SourceHeadSha), GitObjectId.Parse(TestedSha)]));

        var pushMetadata = GitHubActionsBuildMetadata.Create("push", TrustedSha, null, null);
        GitHubActionsBuildService.ValidateTestedIdentity(
            pushMetadata,
            GitObjectId.Parse(TrustedSha),
            []);
        Assert.Throws<InvalidOperationException>(() =>
            GitHubActionsBuildService.ValidateTestedIdentity(
                pushMetadata,
                GitObjectId.Parse(TestedSha),
                []));
    }

    private static string CreateTemporaryRepository()
    {
        var path = Path.Join(Path.GetTempPath(), $"builder-identity-{Guid.NewGuid():N}");
        var engPath = Path.Join(path, "eng");
        Directory.CreateDirectory(engPath);
        File.WriteAllText(
            Path.Join(engPath, "Versions.props"),
            "<Project><PropertyGroup><WpfRuntimeCiNuGetVersionPrefix>1.0.0.1-test</WpfRuntimeCiNuGetVersionPrefix></PropertyGroup></Project>");
        return path;
    }

    private static string CreateTemporaryFile(string content)
    {
        var path = Path.Join(Path.GetTempPath(), $"builder-event-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, content);
        return path;
    }
}

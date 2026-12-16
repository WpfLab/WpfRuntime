using System.ComponentModel;
using System.Net.Http;
using DotNetCampus.Cli;
using DotNetCampus.Cli.Compiler;
using Octokit;

namespace WpfReorganize.Builder;

[Command("release-notes")]
internal sealed class ReleaseNotesCommand : ICommandHandler
{
    [Option("from-tag")]
    public string? FromTag { get; init; }

    [Option("to-tag")]
    public string? ToTag { get; init; }

    [Option("output")]
    public string? Output { get; init; }

    public async Task<int> RunAsync()
    {
        if (string.IsNullOrWhiteSpace(FromTag) || string.IsNullOrWhiteSpace(ToTag))
        {
            Log.Error(BuilderResources.ReleaseNotesTagsRequired);
            return 2;
        }

        var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
        {
            Log.Error(BuilderResources.ReleaseNotesTokenRequired);
            return 2;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, args) =>
        {
            args.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;
        try
        {
            var cancellationToken = cancellation.Token;
            var root = RepositoryLocator.FindRepoRoot();
            var gitPath = await GitService.FindGitAsync(root, cancellationToken);
            var git = new GitService(gitPath);
            var commits = await git.GetReleaseCommitsAsync(root, FromTag, ToTag, cancellationToken);
            var repository = await git.GetReleaseRepositoryAsync(root, cancellationToken);
            var client = GitHubPullRequestService.CreateClient(token.Trim());
            client.SetRequestTimeout(TimeSpan.FromSeconds(30));
            var service = new ReleaseNotesService(new ReleaseNotesGitHubClient(client));
            var notes = await service.GenerateAsync(repository, FromTag, ToTag, commits, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var warning in notes.Warnings)
            {
                Console.Error.WriteLine($"[WARN] {warning}");
            }

            if (string.IsNullOrWhiteSpace(Output))
            {
                Console.Write(notes.Markdown);
            }
            else
            {
                await File.WriteAllTextAsync(Output, notes.Markdown, cancellationToken);
            }

            return 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or ApiException
                                          or HttpRequestException or IOException or UnauthorizedAccessException
                                          or TimeoutException or Win32Exception or OperationCanceledException)
        {
            Log.Error(exception.Message);
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }
}

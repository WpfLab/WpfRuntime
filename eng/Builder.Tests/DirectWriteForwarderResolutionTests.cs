using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class DirectWriteForwarderResolutionTests
{
    [Theory]
    [InlineData("net6.0-windows", "win-x86", "net6.0")]
    [InlineData("net8.0-windows", "win-x64", "net8.0")]
    [InlineData("net9.0-windows10.0.19041.0", "win-x86", "net8.0")]
    public async Task TargetsSelectMatchingDirectWriteAndNativePublishAssetsAsync(string consumerFramework, string rid, string assetFramework)
    {
        var packageDirectory = Path.Join(Path.GetTempPath(), $"builder-directwrite-{Guid.NewGuid():N}");
        foreach (var framework in new[] { "net6.0", "net8.0" })
        {
            foreach (var runtimeIdentifier in new[] { "win-x64", "win-x86" })
            {
                var libDirectory = Path.Join(packageDirectory, "runtimes", runtimeIdentifier, "lib", framework);
                var nativeDirectory = Path.Join(packageDirectory, "native", framework, runtimeIdentifier);
                Directory.CreateDirectory(libDirectory);
                Directory.CreateDirectory(nativeDirectory);
                File.WriteAllText(Path.Join(libDirectory, "DirectWriteForwarder.dll"), "forwarder");
                File.WriteAllText(Path.Join(libDirectory, "ijwhost.dll"), "host");
                File.WriteAllText(Path.Join(nativeDirectory, "ijwhost.dll"), "duplicate-host");
                File.WriteAllText(Path.Join(nativeDirectory, "wpfgfx_cor3.dll"), "stale-mil");
                File.WriteAllText(Path.Join(nativeDirectory, "PresentationNative_cor3.dll"), "native");
            }
        }

        var milDirectory = Directory.CreateDirectory(Path.Join(packageDirectory, "runtimes", rid, "native")).FullName;
        var milPath = Path.Join(milDirectory, "wpfgfx_cor3.dll");
        File.WriteAllText(milPath, "shared-mil");
        NuGetPackageService.GenerateBuildTransitiveFiles(packageDirectory);
        var projectPath = Path.Join(packageDirectory, "DirectWrite.proj");
        var resultPath = Path.Join(packageDirectory, "assets.txt");
        File.WriteAllText(projectPath, $$"""
            <Project>
              <PropertyGroup>
                <TargetFramework>{{consumerFramework}}</TargetFramework>
                <RuntimeIdentifier>{{rid}}</RuntimeIdentifier>
              </PropertyGroup>
              <Import Project="buildTransitive/{{PackageMetadata.Id}}.targets" />
              <ItemGroup>
                <ResolvedFileToPublish Include="inbox/ijwhost.dll" RelativePath="ijwhost.dll" />
                <ResolvedFileToPublish Include="{{milPath}}" RelativePath="wpfgfx_cor3.dll" />
              </ItemGroup>
              <Target Name="_HandleFileConflictsForPublish">
                <WriteLinesToFile File="{{resultPath}}" Lines="@(Reference->'%(Identity)|%(HintPath)');@(ResolvedFileToPublish->'%(RelativePath)|%(Identity)')" Overwrite="true" />
              </Target>
            </Project>
            """);

        var result = await ProcessRunner.RunAsync(new ProcessRunOptions(
            "dotnet", packageDirectory, "msbuild", projectPath, "-target:_HandleFileConflictsForPublish", "-nologo", "-verbosity:quiet"));
        Assert.True(result.ExitCode == 0, $"{result.StandardOutput}{Environment.NewLine}{result.StandardError}");
        var assets = File.ReadAllLines(resultPath)
            .Select(line => line.Replace('\\', '/'))
            .Select(line => line[..line.IndexOf('|')] + "|" + Path.GetRelativePath(packageDirectory, line[(line.IndexOf('|') + 1)..]).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                $"DirectWriteForwarder|runtimes/{rid}/lib/{assetFramework}/DirectWriteForwarder.dll",
                $"PresentationNative_cor3.dll|native/{assetFramework}/{rid}/PresentationNative_cor3.dll",
                $"ijwhost.dll|runtimes/{rid}/lib/{assetFramework}/ijwhost.dll",
                $"wpfgfx_cor3.dll|runtimes/{rid}/native/wpfgfx_cor3.dll",
            ],
            assets);
    }
}
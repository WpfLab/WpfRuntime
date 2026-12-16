using System.Security;

using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class WindowsDesktopReferenceResolutionTests
{
    private const string PackName = "Microsoft.WindowsDesktop.App.Ref";

    [Theory]
    [InlineData("net8.0", "8.0.6")]
    [InlineData("net6.0", "6.0.36")]
    public async Task AddWindowsDesktopReferencesPrefersSdkPackAsync(string framework, string pinnedVersion)
    {
        var directory = CreateTestDirectory();
        var sdkReference = CreatePackReference(Path.Join(directory, "sdk-packs"), PackName, pinnedVersion, framework);
        CreatePackReference(Path.Join(directory, "program-files", "dotnet", "packs"), PackName, pinnedVersion, framework);
        CreatePackReference(Path.Join(directory, "nuget"), PackName.ToLowerInvariant(), pinnedVersion, framework);

        var reference = await ResolveReferenceAsync(directory, framework);

        Assert.Equal(sdkReference, reference);
    }

    [Theory]
    [InlineData("net8.0", "8.0.10-preview.1")]
    [InlineData("net6.0", "6.0.9")]
    public async Task AddWindowsDesktopReferencesUsesAvailablePackWithRequiredReferencesAsync(string framework, string version)
    {
        var directory = CreateTestDirectory();
        var sdkPackRoot = Path.Join(directory, "sdk-packs");
        CreatePackReference(sdkPackRoot, PackName, "9.0.1", "net9.0");
        Directory.CreateDirectory(Path.Join(sdkPackRoot, PackName, "8.0.99", "ref", framework));
        var expectedReference = CreatePackReference(sdkPackRoot, PackName, version, framework);

        var reference = await ResolveReferenceAsync(directory, framework);

        Assert.Equal(expectedReference, reference);
    }

    [Theory]
    [InlineData("net8.0", "net6.0", "6.0.10")]
    [InlineData("net8.0", "net9.0", "9.0.1")]
    public async Task WhenFrameworkIsMissingThenHighestAvailablePackIsUsedAsync(
        string framework, string fallbackFramework, string fallbackVersion)
    {
        var directory = CreateTestDirectory();
        CreatePackReference(Path.Join(directory, "sdk-packs"), PackName, "6.0.9", "net6.0");
        var expected = CreatePackReference(Path.Join(directory, "nuget"), PackName.ToLowerInvariant(),
            fallbackVersion, fallbackFramework);

        var reference = await ResolveReferenceAsync(directory, framework);

        Assert.Equal(expected, reference);
    }

    [Theory]
    [InlineData("net8.0", "8.0.6")]
    [InlineData("net6.0", "6.0.36")]
    public async Task AddWindowsDesktopReferencesPrefersExplicitOverrideAsync(string framework, string pinnedVersion)
    {
        var directory = CreateTestDirectory();
        CreatePackReference(Path.Join(directory, "sdk-packs"), PackName, pinnedVersion, framework);
        var overrideDirectory = Path.Join(directory, "override");
        var overrideReference = CreateAccessibilityReference(overrideDirectory);

        var reference = await ResolveReferenceAsync(directory, framework, overrideDirectory);

        Assert.Equal(overrideReference, reference);
    }

    private static string CreateTestDirectory() => Directory.CreateTempSubdirectory("builder-desktop-references-").FullName;

    private static string CreatePackReference(string packRoot, string packName, string version, string framework) =>
        CreateAccessibilityReference(Path.Join(packRoot, packName, version, "ref", framework));

    private static string CreateAccessibilityReference(string referenceDirectory)
    {
        Directory.CreateDirectory(referenceDirectory);
        var path = Path.Join(referenceDirectory, "Accessibility.dll");
        File.WriteAllText(path, "reference");
        return path;
    }

    private static async Task<string> ResolveReferenceAsync(string directory, string framework, string? overrideDirectory = null)
    {
        var repositoryRoot = FindRepositoryRoot();
        File.Copy(Path.Join(repositoryRoot, "global.json"), Path.Join(directory, "global.json"));
        File.Copy(Path.Join(repositoryRoot, "NuGet.config"), Path.Join(directory, "NuGet.config"));
        // Arcade uses the directory containing global.json to locate eng/Versions.props.
        var engineeringDirectory = Directory.CreateDirectory(Path.Join(directory, "eng")).FullName;
        File.Copy(Path.Join(repositoryRoot, "eng", "Versions.props"), Path.Join(engineeringDirectory, "Versions.props"));
        var propsPath = SecurityElement.Escape(Path.Join(repositoryRoot, "Directory.Build.props"));
        var targetsPath = SecurityElement.Escape(Path.Join(repositoryRoot, "Directory.Build.targets"));
        var overridePath = overrideDirectory is null
            ? string.Empty
            : SecurityElement.Escape(Path.TrimEndingDirectorySeparator(overrideDirectory) + Path.DirectorySeparatorChar);
        var projectPath = Path.Join(directory, "ReferenceResolution.proj");
        File.WriteAllText(projectPath, $$"""
            <Project>
              <PropertyGroup>
                <VCTargetsPath>$(MSBuildProjectDirectory)/unused/</VCTargetsPath>
                <ProgramW6432>$(MSBuildProjectDirectory)/program-files</ProgramW6432>
                <NuGetPackageRoot>$(MSBuildProjectDirectory)/nuget/</NuGetPackageRoot>
                <WpfWindowsDesktopReferencePath>{{overridePath}}</WpfWindowsDesktopReferencePath>
              </PropertyGroup>
              <Import Project="{{propsPath}}" />
              <ItemGroup>
                <MicrosoftPrivateWinFormsReference Include="Accessibility" />
              </ItemGroup>
              <Import Project="{{targetsPath}}" />
              <Target Name="CaptureReferences" DependsOnTargets="AddWindowsDesktopReferences">
                <WriteLinesToFile File="references.txt" Lines="@(Reference->'%(FullPath)')" Overwrite="true" />
              </Target>
            </Project>
            """);

        var result = await ProcessRunner.RunAsync(new ProcessRunOptions(
            "dotnet", directory, "msbuild", projectPath, "-target:CaptureReferences", "-nologo", "-verbosity:quiet",
            $"-property:WpfRuntimeTargetFramework={framework}",
            $"-property:NetCoreTargetingPackRoot={Path.Join(directory, "sdk-packs")}"));
        Assert.True(result.ExitCode == 0,
            $"MSBuild failed with exit code {result.ExitCode} for {projectPath}.{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}{result.StandardError}");
        return Assert.Single(File.ReadAllLines(Path.Join(directory, "references.txt")));
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Join(directory.FullName, "Microsoft.Dotnet.Wpf.slnx")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Repository root was not found.");
    }
}

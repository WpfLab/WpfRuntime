using System.Xml.Linq;
using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class BuildServiceTests
{
    [Fact]
    public void PresentationBuildTasksProjectTargetsNet472AndSelectedRuntimeFramework()
    {
        var repositoryRoot = FindRepositoryRoot();
        var projectPath = Path.Join(
            repositoryRoot,
            "src",
            "Microsoft.DotNet.Wpf",
            "src",
            "PresentationBuildTasks",
            "PresentationBuildTasks.csproj");
        var document = XDocument.Load(projectPath);
        var targetFrameworks = document.Descendants()
            .Single(element => element.Name.LocalName == "TargetFrameworks")
            .Value;

        Assert.Equal("net472;$(WpfRuntimeTargetFramework)", targetFrameworks);
    }

    [Fact]
    public void StrongNameIdentityMatchesOriginalWpfProjectClassification()
    {
        var repositoryRoot = FindRepositoryRoot();
        var directoryBuildProps = XDocument.Load(Path.Join(repositoryRoot, "Directory.Build.props"));
        var strongNameImport = directoryBuildProps.Descendants()
            .Single(element =>
                element.Name.LocalName == "Import" &&
                string.Equals((string?)element.Attribute("Project"), @"eng\WpfStrongName.props", StringComparison.Ordinal));
        var strongNameDocument = XDocument.Load(Path.Join(repositoryRoot, (string)strongNameImport.Attribute("Project")!));
        var ecmaProjects = strongNameDocument.Descendants()
            .Single(element => element.Name.LocalName == "_WpfEcmaStrongNameProjects")
            .Value;

        Assert.Contains("System.Xaml;", ecmaProjects, StringComparison.Ordinal);
        Assert.DoesNotContain("PresentationFramework;", ecmaProjects, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Windows.Controls.Ribbon;", ecmaProjects, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Windows.Presentation;", ecmaProjects, StringComparison.Ordinal);
    }

    [Fact]
    public void RibbonStrongNameIdentityMatchesFriendAssemblyContract()
    {
        var repositoryRoot = FindRepositoryRoot();
        var refAssemblyAttributes = File.ReadAllText(Path.Join(
            repositoryRoot,
            "src",
            "Microsoft.DotNet.Wpf",
            "src",
            "Shared",
            "RefAssemblyAttrs.cs"));

        Assert.Contains(
            "SystemWindowsControlsRibbon = \"System.Windows.Controls.Ribbon, PublicKey=\" + WCP_PUBLIC_KEY_STRING",
            refAssemblyAttributes,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SystemWindowsPresentationStrongNameIdentityMatchesFriendAssemblyContract()
    {
        var repositoryRoot = FindRepositoryRoot();
        var refAssemblyAttributes = File.ReadAllText(Path.Join(
            repositoryRoot,
            "src",
            "Microsoft.DotNet.Wpf",
            "src",
            "Shared",
            "RefAssemblyAttrs.cs"));

        Assert.Contains(
            "SystemWindowsPresentation = \"System.Windows.Presentation, PublicKey=\" + WCP_PUBLIC_KEY_STRING",
            refAssemblyAttributes,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PackageBuildEnablesWpfReferenceDiagnostics()
    {
        var arguments = PackageTestService.GetBuildArguments(
            "PackageTestApp.csproj",
            "net9.0-windows",
            "win-x86",
            "NuGet.Config",
            "packages");

        Assert.Contains("--property:WpfRuntimeReferenceDiagnostics=true", arguments, StringComparison.Ordinal);
        Assert.Contains("--property:GenerateTemporaryTargetAssemblyDebuggingInformation=true", arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void PackageBuildIsFrameworkDependent()
    {
        var arguments = PackageTestService.GetBuildArguments(
            "PackageTestApp.csproj",
            "net8.0-windows",
            "win-x86",
            "NuGet.Config",
            "packages");

        Assert.Contains("--property:SelfContained=false", arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void PackagePublishAcceptsWindowsDesktopSharedFrameworkDependency()
    {
        var publishDirectory = Path.Join(Path.GetTempPath(), $"builder-runtimeconfig-{Guid.NewGuid():N}");
        Directory.CreateDirectory(publishDirectory);
        File.WriteAllText(
            Path.Join(publishDirectory, "PackageProbe.runtimeconfig.json"),
            """
            {
              "runtimeOptions": {
                "frameworks": [
                  { "name": "Microsoft.NETCore.App", "version": "8.0.0" },
                  { "name": "Microsoft.WindowsDesktop.App", "version": "8.0.0" }
                ]
              }
            }
            """);

        PackageTestService.ValidatePublishedFrameworkDependencies(
            publishDirectory,
            "PackageProbe",
            "net8.0-windows",
            "win-x64");
    }

    [Fact]
    public void PackagePublishAcceptsSelfContainedFrameworkDependencies()
    {
        var publishDirectory = Path.Join(Path.GetTempPath(), $"builder-runtimeconfig-{Guid.NewGuid():N}");
        Directory.CreateDirectory(publishDirectory);
        File.WriteAllText(
            Path.Join(publishDirectory, "PackageProbe.runtimeconfig.json"),
            """
            {
              "runtimeOptions": {
                "includedFrameworks": [
                  { "name": "Microsoft.NETCore.App", "version": "8.0.0" },
                  { "name": "Microsoft.WindowsDesktop.App", "version": "8.0.0" }
                ]
              }
            }
            """);

        PackageTestService.ValidatePublishedFrameworkDependencies(
            publishDirectory,
            "PackageProbe",
            "net8.0-windows",
            "win-x86");
    }

    [Fact]
    public void PackagePublishRejectsMissingWindowsDesktopSharedFrameworkDependency()
    {
        var publishDirectory = Path.Join(Path.GetTempPath(), $"builder-runtimeconfig-{Guid.NewGuid():N}");
        Directory.CreateDirectory(publishDirectory);
        File.WriteAllText(
            Path.Join(publishDirectory, "PackageProbe.runtimeconfig.json"),
            """
            {
              "runtimeOptions": {
                "framework": {
                  "name": "Microsoft.NETCore.App",
                  "version": "8.0.0"
                }
              }
            }
            """);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            PackageTestService.ValidatePublishedFrameworkDependencies(
                publishDirectory,
                "PackageProbe",
                "net8.0-windows",
                "win-x64"));

        Assert.Contains("must retain Microsoft.WindowsDesktop.App", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PackagePublishRejectsMissingDirectWriteForwarderRuntimeDependency()
    {
        var publishDirectory = Path.Join(Path.GetTempPath(), $"builder-deps-{Guid.NewGuid():N}");
        Directory.CreateDirectory(publishDirectory);
        File.WriteAllText(
            Path.Join(publishDirectory, "PackageProbe.deps.json"),
            """
            {
              "targets": {
                ".NETCoreApp,Version=v8.0/win-x64": {
                  "PackageProbe/1.0.0": {
                    "runtime": {
                      "PackageProbe.dll": {}
                    }
                  }
                }
              }
            }
            """);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            PackageTestService.ValidatePublishedRuntimeDependencies(
                publishDirectory,
                "PackageProbe",
                "net8.0-windows",
                "win-x64"));

        Assert.Contains("must contain DirectWriteForwarder.dll", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PackagePublishAcceptsDirectWriteForwarderRuntimeDependency()
    {
        var publishDirectory = Path.Join(Path.GetTempPath(), $"builder-deps-{Guid.NewGuid():N}");
        Directory.CreateDirectory(publishDirectory);
        File.WriteAllText(
            Path.Join(publishDirectory, "PackageProbe.deps.json"),
            """
            {
              "runtimeTarget": { "name": ".NETCoreApp,Version=v8.0/win-x64" },
              "targets": {
                ".NETCoreApp,Version=v8.0/win-x64": {
                  "WpfLab.WpfRuntime/1.0.0": {
                    "native": { "runtimes/win-x64/native/wpfgfx_cor3.dll": {} }
                  },
                  "DirectWriteForwarder/0.0.0.0": {
                    "runtime": {
                      "DirectWriteForwarder.dll": {
                        "assemblyVersion": "0.0.0.0",
                        "fileVersion": "0.0.0.0"
                      }
                    }
                  }
                }
              }
            }
            """);

        PackageTestService.ValidatePublishedRuntimeDependencies(
            publishDirectory,
            "PackageProbe",
            "net8.0-windows",
            "win-x64");
    }

    [Fact]
    public void PackagePublishAcceptsRestoredDependencyProvidedBySharedFramework()
    {
        var assetsPath = Path.Join(Path.GetTempPath(), $"builder-assets-{Guid.NewGuid():N}.json");
        File.WriteAllText(
            assetsPath,
            """
            {
              "libraries": {
                "System.Configuration.ConfigurationManager/8.0.0": {
                  "type": "package"
                }
              }
            }
            """);

        PackageTestService.ValidateRestoredPackageDependencies(
            assetsPath,
            [new PackageDependency("System.Configuration.ConfigurationManager", "8.0.0")],
            "PackageProbe",
            "net8.0-windows",
            "win-x86");
    }

    [Fact]
    public void PackagePublishRejectsDependencyMissingFromRestoreAssets()
    {
        var assetsPath = Path.Join(Path.GetTempPath(), $"builder-assets-{Guid.NewGuid():N}.json");
        File.WriteAllText(assetsPath, """{ "libraries": {} }""");

        var exception = Assert.Throws<InvalidOperationException>(() =>
            PackageTestService.ValidateRestoredPackageDependencies(
                assetsPath,
                [new PackageDependency("System.Configuration.ConfigurationManager", "8.0.0")],
                "PackageProbe",
                "net8.0-windows",
                "win-x86"));

        Assert.Contains("was not restored", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeAssembliesAreBuiltInReleaseWithPortableSymbols()
    {
        var arguments = BuildService.GetRuntimeBuildArguments(
            "WindowsBase.csproj",
            "x86",
            "build.log");

        Assert.Contains(
            $"/p:Configuration=Release /p:Platform=x86 /p:WpfRuntimeAssemblyVersion={PackageMetadata.RuntimeAssemblyVersion} /p:DebugSymbols=true /p:DebugType=portable",
            arguments,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("net6.0")]
    [InlineData("net8.0")]
    public void RuntimeBuildPassesSelectedFrameworkToMSBuild(string framework)
    {
        var arguments = BuildService.GetRuntimeBuildArguments("WindowsBase.csproj", "x64", "build.log", framework);

        Assert.Contains($"/p:WpfRuntimeTargetFramework={framework} ", arguments, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DirectWriteForwarder.vcxproj", "x64", "net6.0")]
    [InlineData("PresentationFramework.csproj", "x86", "net8.0")]
    public void RuntimeBuildPassesIsolatedPackRootToProjectGraph(string project, string platform, string framework)
    {
        const string root = @"C:\CI workspace\.nuget\packages";
        var arguments = BuildService.GetRuntimeBuildArguments(project, platform, "build.log", framework, root);

        Assert.Contains($"/p:WpfRuntimePackRoot=\"{root}\" ", arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuildDefaultsToNet80()
    {
        var arguments = BuildService.GetRuntimeBuildArguments("WindowsBase.csproj", "x64", "build.log");

        Assert.Contains("/p:WpfRuntimeTargetFramework=net8.0", arguments, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("net6.0", "6.0.36")]
    [InlineData("net8.0", "8.0.6")]
    public void PackagePathsAreSelectedByFramework(string framework, string version)
    {
        var paths = new Dictionary<string, string>
        {
            ["net6.0/ref"] = "6.0.36",
            ["net8.0/ref"] = "8.0.6",
            ["ref"] = "unqualified",
        };

        var selected = WpfRuntimeDefinition.GetPackagePathsForFramework(paths, framework);

        Assert.Equal(new KeyValuePair<string, string>("ref", version), Assert.Single(selected));
    }

    [Theory]
    [InlineData("net6.0")]
    [InlineData("net8.0")]
    public void ReferenceCollectionUsesOnlyTheRequestedFramework(string framework)
    {
        var artifactsDir = Path.Join(Path.GetTempPath(), $"builder-artifacts-{Guid.NewGuid():N}");
        var releaseDir = Path.Join(artifactsDir, "bin", "WindowsBase-ref", "x64", "Release");
        CreateAssemblyFile(Path.Join(releaseDir, "net6.0", "WindowsBase.dll"));
        CreateAssemblyFile(Path.Join(releaseDir, "net8.0", "WindowsBase.dll"));

        var collected = AssemblyCollector.CollectReferenceDlls(FindRepositoryRoot(), artifactsDir, framework);

        Assert.Equal(Path.Join(releaseDir, framework, "WindowsBase.dll"), collected["WindowsBase.dll"]);
    }

    [Fact]
    public void RuntimeCollectionDoesNotFallBackToAnotherManagedFrameworkOrPlatform()
    {
        var artifactsDir = Path.Join(Path.GetTempPath(), $"builder-artifacts-{Guid.NewGuid():N}");
        var projectDir = Path.Join(artifactsDir, "bin", "WindowsBase");
        CreateAssemblyFile(Path.Join(projectDir, "x64", "Release", "net6.0", "WindowsBase.dll"));
        CreateAssemblyFile(Path.Join(projectDir, "x86", "Release", "net8.0", "WindowsBase.dll"));
        CreateAssemblyFile(Path.Join(projectDir, "x86", "Release", "WindowsBase.dll"));

        var collected = AssemblyCollector.CollectRuntimeDlls(FindRepositoryRoot(), artifactsDir, "x86", "net6.0");

        Assert.Empty(collected);
    }

    [Theory]
    [InlineData("x64", "x64")]
    [InlineData("x86", "Win32")]
    public void RuntimeCollectionPrefersTheFrameworkSpecificCppCliOutput(string platform, string outputPlatform)
    {
        var artifactsDir = Path.Join(Path.GetTempPath(), $"builder-artifacts-{Guid.NewGuid():N}");
        var projectDir = Path.Join(artifactsDir, "bin", "DirectWriteForwarder");
        var expected = Path.Join(projectDir, outputPlatform, "Release", "net6.0", "DirectWriteForwarder.dll");
        CreateAssemblyFile(expected);
        CreateAssemblyFile(Path.Join(projectDir, platform, "Release", "DirectWriteForwarder.dll"));

        var collected = AssemblyCollector.CollectRuntimeDlls(FindRepositoryRoot(), artifactsDir, platform, "net6.0");

        Assert.Equal(expected, collected["DirectWriteForwarder.dll"]);
    }

    private static void CreateAssemblyFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
    }

    [Fact]
    public void RuntimeAssemblyVersionUsesAppLocalIsolationIdentity()
    {
        Assert.Equal("42.42.42.42424", PackageMetadata.RuntimeAssemblyVersion);
    }

    [Fact]
    public void DirectWriteForwarderAssemblyVersionFallsBackForNonPackageBuilds()
    {
        string project = File.ReadAllText(Path.Join(
            FindRepositoryRoot(),
            "src",
            "Microsoft.DotNet.Wpf",
            "src",
            "DirectWriteForwarder",
            "DirectWriteForwarder.vcxproj"));

        Assert.Contains(
            "<DirectWriteForwarderAssemblyVersion Condition=\"'$(DirectWriteForwarderAssemblyVersion)' == ''\">$(AssemblyVersion)</DirectWriteForwarderAssemblyVersion>",
            project,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("x64", "net472", "net8.0")]
    [InlineData("x64", "net6.0", "net6.0")]
    [InlineData("x64", "net8.0", "net8.0")]
    [InlineData("x86", "net472", "net8.0")]
    public void PresentationBuildTasksUsesSupportedHostPlatformAndExplicitTargetFramework(
        string outputPlatform,
        string targetFramework,
        string runtimeFramework)
    {
        var arguments = BuildService.GetPresentationBuildTasksBuildArguments(
            "PresentationBuildTasks.csproj",
            outputPlatform,
            targetFramework,
            "build.log");

        Assert.Contains(
            $"/p:Configuration=Release /p:Platform=x64 /p:WpfNativePlatform={outputPlatform} /p:TargetFramework={targetFramework} /p:WpfRuntimeTargetFramework={runtimeFramework}",
            arguments,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PresentationBuildTasksOutputPathMatchesPackagingLayout()
    {
        var path = BuildService.GetPresentationBuildTasksOutputPath(
            "artifacts",
            "x64",
            "net8.0");

        Assert.Equal(
            Path.Join("artifacts", "bin", "PresentationBuildTasks", "x64", "Release", "net8.0", "PresentationBuildTasks.dll"),
            path);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Join(directory.FullName, "Microsoft.Dotnet.Wpf.slnx")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Repository root was not found.");
    }
}

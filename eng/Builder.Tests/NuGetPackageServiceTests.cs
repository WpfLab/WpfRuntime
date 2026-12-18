using System.IO.Compression;
using System.Xml.Linq;
using WpfReorganize.Builder;

namespace WpfReorganize.Builder.Tests;

public sealed class NuGetPackageServiceTests
{
    [Theory]
    [InlineData("win-x64")]
    [InlineData("win-x86")]
    public void CopyNativeDllsUsesNet8OnlyForMil(string rid)
    {
        var root = CreateStagingDirectory();
        var runtime = Path.Join(root, "net6.0");
        var mil = Path.Join(root, "net8.0");
        foreach (var package in new[] { runtime, mil })
        {
            var source = Directory.CreateDirectory(Path.Join(package, "runtimes", rid, "native"));
            File.WriteAllText(Path.Join(source.FullName, "wpfgfx_cor3.dll"), package);
            File.WriteAllText(Path.Join(source.FullName, "PresentationNative_cor3.dll"), package);
        }

        var destination = Path.Join(root, "output");
        NuGetPackageService.CopyNativeDllsFromPackage(
            new Dictionary<string, string> { [rid] = runtime }, rid, destination, mil);

        Assert.Equal((mil, runtime),
            (File.ReadAllText(Path.Join(destination, "wpfgfx_cor3.dll")),
             File.ReadAllText(Path.Join(destination, "PresentationNative_cor3.dll"))));
    }

    [Fact]
    public void CopyIjwHostFromPackageCopiesFileToNativeAndRuntimeLibDirectories()
    {
        var packageRoot = Path.Join(Path.GetTempPath(), $"builder-host-package-{Guid.NewGuid():N}");
        var sourceDirectory = Path.Join(packageRoot, "runtimes", "win-x64", "native");
        Directory.CreateDirectory(sourceDirectory);
        File.WriteAllText(Path.Join(sourceDirectory, "ijwhost.dll"), "ijw-host");
        var nativeDirectory = Path.Join(Path.GetTempPath(), $"builder-native-{Guid.NewGuid():N}");
        var runtimeLibDirectory = Path.Join(Path.GetTempPath(), $"builder-runtime-lib-{Guid.NewGuid():N}");

        NuGetPackageService.CopyIjwHostFromPackage(
            new Dictionary<string, string> { ["host-win-x64"] = packageRoot },
            "win-x64",
            nativeDirectory,
            runtimeLibDirectory);

        Assert.Equal(
            ("ijw-host", "ijw-host"),
            (File.ReadAllText(Path.Join(nativeDirectory, "ijwhost.dll")),
             File.ReadAllText(Path.Join(runtimeLibDirectory, "ijwhost.dll"))));
    }

    [Fact]
    public void GenerateNuspecIncludesRepositoryReadme()
    {
        var stagingDirectory = CreateStagingDirectory();

        var readmePath = Path.Join(Path.GetTempPath(), $"builder-readme-{Guid.NewGuid():N}.md");
        File.WriteAllText(readmePath, "# Package README");

        var nuspecPath = NuGetPackageService.GenerateNuspec(stagingDirectory, "1.2.3", [], readmePath);
        var document = XDocument.Load(nuspecPath);
        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        var readme = document.Descendants(ns + "readme").Single().Value;
        var readmeTarget = document.Descendants(ns + "file")
            .Single(element => element.Attribute("src")?.Value == "README.md")
            .Attribute("target")?.Value;
        var packagedContent = File.ReadAllText(Path.Join(stagingDirectory, "README.md"));

        Assert.Equal(("README.md", "README.md", "# Package README"), (readme, readmeTarget, packagedContent));
    }

    [Fact]
    public void GenerateNuspecIncludesPresentationBuildTaskAssets()
    {
        var stagingDirectory = CreateStagingDirectory();

        var readmePath = Path.Join(Path.GetTempPath(), $"builder-readme-{Guid.NewGuid():N}.md");
        File.WriteAllText(readmePath, "# Package README");

        var nuspecPath = NuGetPackageService.GenerateNuspec(stagingDirectory, "1.2.3", [], readmePath);
        var document = XDocument.Load(nuspecPath);
        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        var presentationBuildTaskAssets = document.Descendants(ns + "file")
            .Select(element => element.Attribute("src")?.Value)
            .Where(value => value?.StartsWith("buildTransitive\\", StringComparison.Ordinal) == true
                || value?.StartsWith("tools\\net8.0\\", StringComparison.Ordinal) == true)
            .ToList();

        Assert.Equal(
            [
                $"buildTransitive\\{PackageMetadata.Id}.props",
                $"buildTransitive\\{PackageMetadata.Id}.targets",
                "tools\\net8.0\\PresentationBuildTasks.dll",
                "tools\\net8.0\\PresentationBuildTasks.deps.json",
                "tools\\net8.0\\System.Reflection.MetadataLoadContext.dll"
            ],
            presentationBuildTaskAssets);
    }

    [Fact]
    public void GenerateNuspecUsesDirectoriesForPresentationBuildTaskTargets()
    {
        var stagingDirectory = CreateStagingDirectory();

        var readmePath = Path.Join(Path.GetTempPath(), $"builder-readme-{Guid.NewGuid():N}.md");
        File.WriteAllText(readmePath, "# Package README");

        var nuspecPath = NuGetPackageService.GenerateNuspec(stagingDirectory, "1.2.3", [], readmePath);
        var document = XDocument.Load(nuspecPath);
        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        var targets = document.Descendants(ns + "file")
            .Where(element => element.Attribute("src")?.Value.StartsWith("buildTransitive\\", StringComparison.Ordinal) == true
                || element.Attribute("src")?.Value.StartsWith("tools\\net8.0\\", StringComparison.Ordinal) == true)
            .Select(element => element.Attribute("target")?.Value
                ?? throw new InvalidDataException("Build task file target is missing"))
            .ToArray();

        Assert.Equal(["buildTransitive", "buildTransitive", "tools\\net8.0", "tools\\net8.0", "tools\\net8.0"], targets);
    }

    [Fact]
    public void PackNuGetContainsBothFrameworksAndIsolatesNativeAssets()
    {
        var stagingDirectory = CreateStagingDirectory();
        StageBuildTools(stagingDirectory);
        foreach (var framework in new[] { "net6.0", "net8.0" })
        {
            File.WriteAllText(Path.Join(stagingDirectory, framework, "ref", framework, "WindowsBase.dll"), framework);
            foreach (var rid in new[] { "win-x64", "win-x86" })
            {
                var runtimeDir = Path.Join(stagingDirectory, framework, "runtimes", rid);
                File.WriteAllText(Path.Join(runtimeDir, "lib", framework, "DirectWriteForwarder.dll"), $"{framework}/{rid}");
                File.WriteAllText(Path.Join(runtimeDir, "native", "wpfgfx_cor3.dll"), $"{framework}/{rid}");
                File.WriteAllText(Path.Join(runtimeDir, "native", "PresentationNative_cor3.dll"), $"{framework}/{rid}");
            }
        }

        var readmePath = Path.Join(Path.GetTempPath(), $"builder-readme-{Guid.NewGuid():N}.md");
        File.WriteAllText(readmePath, "# Package README");
        var nuspecPath = NuGetPackageService.GenerateNuspec(stagingDirectory, "1.2.3", [], readmePath);
        var outputDirectory = Path.Join(Path.GetTempPath(), $"builder-package-output-{Guid.NewGuid():N}");

        var packagePath = NuGetPackageService.PackNuGet(nuspecPath, outputDirectory);
        using var archive = ZipFile.OpenRead(packagePath);
        var entries = archive.Entries.Select(entry => entry.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("tools/net8.0/PresentationBuildTasks.dll", entries);
        Assert.Equal(
            ["runtimes/win-x64/native/wpfgfx_cor3.dll", "runtimes/win-x86/native/wpfgfx_cor3.dll"],
            archive.Entries.Select(entry => entry.FullName)
                .Where(path => path.EndsWith("/wpfgfx_cor3.dll", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal));
        foreach (var rid in new[] { "win-x64", "win-x86" })
        {
            var mil = Assert.Single(archive.Entries, entry => entry.FullName == $"runtimes/{rid}/native/wpfgfx_cor3.dll");
            using var reader = new StreamReader(mil.Open());
            Assert.Equal($"net8.0/{rid}", reader.ReadToEnd());
        }
        foreach (var framework in new[] { "net6.0", "net8.0" })
        {
            Assert.Contains($"ref/{framework}/WindowsBase.dll", entries);
            foreach (var rid in new[] { "win-x64", "win-x86" })
            {
                Assert.Contains($"runtimes/{rid}/lib/{framework}/DirectWriteForwarder.dll", entries);
                var entry = Assert.Single(archive.Entries, entry => entry.FullName == $"native/{framework}/{rid}/PresentationNative_cor3.dll");
                using var reader = new StreamReader(entry.Open());
                Assert.Equal($"{framework}/{rid}", reader.ReadToEnd());
            }
        }
    }

    [Theory]
    [InlineData("build", "win-x86")]
    [InlineData("build", "win-x64")]
    [InlineData("publish", "win-x86")]
    [InlineData("publish", "win-x64")]
    public async Task SdkKeepsPackageMilInOutputAndDepsDespiteInboxConflictAsync(string command, string rid)
    {
        var stagingDirectory = CreateStagingDirectory();
        StageBuildTools(stagingDirectory);
        const string mil = "wpfgfx_cor3.dll";
        var milSource = Path.Join(stagingDirectory, "net8.0", "runtimes", rid, "native", mil);
        File.Copy(Path.Join(Environment.SystemDirectory, "kernel32.dll"), milSource);
        foreach (var assetFramework in new[] { "net6.0", "net8.0" })
        {
            File.WriteAllText(Path.Join(stagingDirectory, assetFramework, "runtimes", rid, "lib", assetFramework, "ijwhost.dll"), "host");
        }
        var readmePath = Path.Join(stagingDirectory, "source.md");
        File.WriteAllText(readmePath, "# Package README");
        var feed = Path.Join(stagingDirectory, "feed");
        NuGetPackageService.PackNuGet(NuGetPackageService.GenerateNuspec(stagingDirectory, "1.2.3", [], readmePath), feed);

        var consumer = Directory.CreateDirectory(Path.Join(stagingDirectory, "consumer")).FullName;
        File.WriteAllText(Path.Join(consumer, "global.json"), """
            { "sdk": { "version": "9.0.100", "rollForward": "latestMajor", "allowPrerelease": false } }
            """);
        var manifest = Path.Join(consumer, "inbox.txt");
        File.WriteAllLines(manifest, ["wpfgfx_cor3.dll|Microsoft.WindowsDesktop.App.Ref||99.0.0.0", "unrelated.dll|Microsoft.WindowsDesktop.App.Ref||99.0.0.0"]);
        var project = Path.Join(consumer, "Probe.csproj");
        File.WriteAllText(project, $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0-windows</TargetFramework>
                <RuntimeIdentifier>{{rid}}</RuntimeIdentifier>
                <SelfContained>false</SelfContained>
                <UseAppHost>false</UseAppHost>
                <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="{{PackageMetadata.Id}}" Version="1.2.3" />
                <PackageConflictPlatformManifests Include="{{manifest}}" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Join(consumer, "Probe.cs"), "internal sealed class Probe { }");

        var output = Path.Join(consumer, "output");
        var result = await ProcessRunner.RunAsync(new ProcessRunOptions(
            "dotnet", consumer, command, project, "--output", output, "--source", feed, "-p:RestorePackagesPath=" + Path.Join(consumer, "packages"), "-p:NuGetAudit=false", "-nologo")
        {
            Timeout = TimeSpan.FromMinutes(1),
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["MSBuildSDKsPath"] = null,
                ["MSBUILD_EXE_PATH"] = null,
                ["DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR"] = null,
            },
        });
        Assert.True(result.ExitCode == 0, $"{result.StandardOutput}{Environment.NewLine}{result.StandardError}");
        using var deps = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Join(output, "Probe.deps.json")));
        var activeTarget = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var nativeAssets = deps.RootElement.GetProperty("targets").GetProperty(activeTarget)
            .GetProperty($"{PackageMetadata.Id}/1.2.3").GetProperty("native");

        Assert.True(nativeAssets.TryGetProperty($"runtimes/{rid}/native/{mil}", out _));
        Assert.Equal(File.ReadAllBytes(milSource), File.ReadAllBytes(Path.Join(output, mil)));
        var filteredManifest = Assert.Single(Directory.EnumerateFiles(Path.Join(consumer, "obj"), "WpfLab.PlatformManifest.txt", SearchOption.AllDirectories));
        var manifestLines = File.ReadAllLines(filteredManifest);
        Assert.Contains("unrelated.dll|Microsoft.WindowsDesktop.App.Ref||99.0.0.0", manifestLines);
        Assert.DoesNotContain(manifestLines, line => line.StartsWith(mil + "|", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GenerateNuspecDeclaresDependenciesForBothAssetFrameworks()
    {
        var stagingDirectory = CreateStagingDirectory();
        var readmePath = Path.Join(stagingDirectory, "source.md");
        File.WriteAllText(readmePath, "# Package README");

        var nuspecPath = NuGetPackageService.GenerateNuspec(stagingDirectory, "1.2.3", [new("System.IO.Packaging", "8.0.0")], readmePath);
        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        var dependencies = XDocument.Load(nuspecPath).Descendants(ns + "dependency")
            .Select(item => ((string?)item.Parent?.Attribute("targetFramework"), (string?)item.Attribute("id"), (string?)item.Attribute("version")));

        Assert.Equal(
            [("net6.0", "System.IO.Packaging", "[8.0.0, )"), ("net8.0", "System.IO.Packaging", "[8.0.0, )")],
            dependencies);
    }

    [Fact]
    public void GenerateBuildTransitivePropsPreservesSdkFrameworkReferences()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveFiles(stagingDirectory);
        var propsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.props"));

        Assert.DoesNotContain("DisableImplicitFrameworkReferences", propsContent, StringComparison.Ordinal);
        Assert.DoesNotContain("FrameworkReference", propsContent, StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsInfersRuntimeIdentifierFromPlatformTarget()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains(
            "Condition=\"'$(RuntimeIdentifier)' == '' And '$(_DotNetCampusWpfRuntimeIdentifier)' == '' And ('$(PlatformTarget)' == 'x64' Or '$(Platform)' == 'x64')\">win-x64",
            targetsContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsInfersRuntimeIdentifierForAnyCpuProjects()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains(
            "Condition=\"'$(RuntimeIdentifier)' == '' And '$(_DotNetCampusWpfRuntimeIdentifier)' == '' And '$(NETCoreSdkRuntimeIdentifier)' == 'win-x64'\">win-x64",
            targetsContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsUsesX86RuntimeWhenPrefer32BitIsEnabled()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains(
            "Or '$(Prefer32Bit)' == 'true')\">win-x86",
            targetsContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsRunsBeforeWpfCompilationStages()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains(
            "BeforeTargets=\"MarkupCompilePass1;GenerateTemporaryTargetAssembly;CoreCompile\"",
            targetsContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GenerateBuildTransitiveTargetsReplacesEveryPackagedWpfReferenceAsync()
    {
        var stagingDirectory = CreateStagingDirectory();
        var referenceDirectory = Path.Join(stagingDirectory, "ref", "net8.0");
        Directory.CreateDirectory(referenceDirectory);
        File.WriteAllText(Path.Join(referenceDirectory, "WindowsBase.dll"), "package-windows-base");
        File.WriteAllText(Path.Join(referenceDirectory, "PresentationFramework.dll"), "package-presentation-framework");
        var runtimeDirectory = Path.Join(stagingDirectory, "runtimes", "win-x64", "lib", "net8.0");
        Directory.CreateDirectory(runtimeDirectory);
        File.WriteAllText(Path.Join(runtimeDirectory, "WindowsFormsIntegration.dll"), "package-windows-forms-integration");
        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);

        var outputPath = Path.Join(stagingDirectory, "references.txt");
        var projectPath = Path.Join(stagingDirectory, "ReferenceReplacement.proj");
        var targetsPath = Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets");
        var projectContent = $$"""
            <Project>
              <PropertyGroup>
                <TargetFramework>net9.0-windows</TargetFramework>
                <RuntimeIdentifier>win-x64</RuntimeIdentifier>
              </PropertyGroup>
              <Import Project="{{targetsPath}}" />
              <Target Name="ResolveReferences">
                <ItemGroup>
                  <ReferencePath Include="inbox\WindowsBase.dll">
                    <Version>9.0.0.0</Version>
                  </ReferencePath>
                  <ReferencePath Include="inbox\PresentationFramework.dll">
                    <Version>9.0.0.0</Version>
                    <FrameworkReferenceName>Microsoft.WindowsDesktop.App</FrameworkReferenceName>
                  </ReferencePath>
                  <ReferencePath Include="inbox\WindowsFormsIntegration.dll">
                    <Version>9.0.0.0</Version>
                    <FrameworkReferenceName>Microsoft.WindowsDesktop.App</FrameworkReferenceName>
                  </ReferencePath>
                  <ReferencePath Include="inbox\System.CodeDom.dll">
                    <Version>9.0.0.0</Version>
                    <FrameworkReferenceName>Microsoft.WindowsDesktop.App</FrameworkReferenceName>
                  </ReferencePath>
                </ItemGroup>
              </Target>
              <Target Name="Validate" DependsOnTargets="ResolveReferences;RemoveInboxWpfReferencesForDotNetCampusWpfLib">
                <WriteLinesToFile File="{{outputPath}}" Lines="@(ReferencePath->'%(Identity)|%(Filename)|%(Version)')" Overwrite="true" />
              </Target>
            </Project>
            """;
        File.WriteAllText(projectPath, projectContent);

        var result = await ProcessRunner.RunAsync(new ProcessRunOptions(
            "dotnet",
            stagingDirectory,
            "msbuild",
            projectPath,
            "-target:Validate",
            "-nologo",
            "-verbosity:quiet"));
        Assert.True(
            result.ExitCode == 0,
            $"MSBuild failed with exit code {result.ExitCode}.{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}{result.StandardError}");
        var references = File.ReadAllLines(outputPath);

        var normalizedReferences = references
            .Select(reference => reference.Replace(@"\\", @"\", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(3, normalizedReferences.Length);
        Assert.Contains(normalizedReferences, reference => reference.Contains(@"\ref\net8.0\WindowsBase.dll|WindowsBase|", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(normalizedReferences, reference => reference.Contains(@"\ref\net8.0\PresentationFramework.dll|PresentationFramework|", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(normalizedReferences, reference => reference.Contains(@"inbox\System.CodeDom.dll|System.CodeDom|9.0.0.0", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(normalizedReferences, reference => reference.Contains(@"inbox\WindowsFormsIntegration.dll", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsCopiesNativeAssetsForInferredRuntimeIdentifier()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains(
            @"native\$(_DotNetCampusWpfAssetFramework)\$(_DotNetCampusWpfRuntimeIdentifier)",
            targetsContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsRegistersDirectWriteForwarderAsPrivateReference()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains(
            @"<Reference Include=""DirectWriteForwarder"">",
            targetsContent,
            StringComparison.Ordinal);
        Assert.Contains(
            @"<HintPath>$(_DotNetCampusWpfRuntimeLib)\DirectWriteForwarder.dll</HintPath>",
            targetsContent,
            StringComparison.Ordinal);
        Assert.Contains(
            "<Private>true</Private>",
            targetsContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsPreservesWindowsDesktopFrameworkReferences()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.DoesNotContain("<FrameworkReference Remove=", targetsContent, StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsRegistersManagedRuntimeAssembliesForDepsFile()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains("<ReferenceDependencyPaths Include=\"@(_DotNetCampusWpfManagedRuntimeDll)\"", targetsContent, StringComparison.Ordinal);
        Assert.Contains("IncludeRuntimeDependency=\"true\"", targetsContent, StringComparison.Ordinal);
        Assert.Contains("<ReferenceCopyLocalPaths Include=\"@(_DotNetCampusWpfManagedRuntimeDll)\"", targetsContent, StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateBuildTransitiveTargetsSelectsSingleIjwHostPublishAsset()
    {
        var stagingDirectory = CreateStagingDirectory();

        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);
        var targetsContent = File.ReadAllText(
            Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets"));

        Assert.Contains(
            @"<_DotNetCampusWpfNativeDll Include=""$(_DotNetCampusWpfRuntimeLib)\ijwhost.dll"" />",
            targetsContent,
            StringComparison.Ordinal);
        Assert.Contains(
            @"<ResolvedFileToPublish Remove=""@(_DotNetCampusWpfNativePublishAsset)"" MatchOnMetadata=""RelativePath"" />",
            targetsContent,
            StringComparison.Ordinal);
        Assert.Contains(
            @"Exclude=""$(_DotNetCampusWpfNativeDir)\ijwhost.dll;$(_DotNetCampusWpfNativeDir)\wpfgfx_cor3.dll"" />",
            targetsContent,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishSelectsPackagedWpfRuntimeAssetsAtTheCorrectStageAsync(bool singleFile)
    {
        var stagingDirectory = CreateStagingDirectory();
        var runtimeDirectory = Path.Join(stagingDirectory, "runtimes", "win-x64", "lib", "net8.0");
        var nativeDirectory = Path.Join(stagingDirectory, "native", "net8.0", "win-x64");
        Directory.CreateDirectory(runtimeDirectory);
        Directory.CreateDirectory(nativeDirectory);
        var managedAsset = Path.Join(runtimeDirectory, "PresentationFramework.dll");
        var nativeAsset = Path.Join(nativeDirectory, "PresentationNative_cor3.dll");
        var nativeHost = Path.Join(nativeDirectory, "ijwhost.dll");
        var managedHost = Path.Join(runtimeDirectory, "ijwhost.dll");
        File.WriteAllText(managedAsset, "package-managed");
        File.WriteAllText(nativeAsset, "package-native");
        File.WriteAllText(nativeHost, "package-host");
        File.WriteAllText(managedHost, "package-host");
        NuGetPackageService.GenerateBuildTransitiveTargets(stagingDirectory);

        var projectPath = Path.Join(stagingDirectory, "Publish.proj");
        var publishDirectory = Path.Join(stagingDirectory, "publish");
        var outputPath = Path.Join(stagingDirectory, "publish-assets.txt");
        var targetsPath = Path.Join(stagingDirectory, "buildTransitive", $"{PackageMetadata.Id}.targets");
        File.WriteAllText(projectPath, $$"""
            <Project>
              <PropertyGroup>
                <TargetFramework>net8.0-windows</TargetFramework>
                <RuntimeIdentifier>win-x64</RuntimeIdentifier>
                <PublishDir>{{publishDirectory}}</PublishDir>
              </PropertyGroup>
              <Import Project="{{targetsPath}}" />
              <Target Name="ComputeResolvedFilesToPublishList">
                <ItemGroup>
                  <ResolvedFileToPublish Include="inbox/PresentationFramework.dll" RelativePath="PresentationFramework.dll" />
                  <ResolvedFileToPublish Include="inbox/fr/PresentationFramework.dll" RelativePath="fr/PresentationFramework.dll" />
                  <ResolvedFileToPublish Include="inbox/ijwhost.dll" RelativePath="ijwhost.dll" />
                </ItemGroup>
              </Target>
              <Target Name="_HandleFileConflictsForPublish" DependsOnTargets="ComputeResolvedFilesToPublishList">
                <WriteLinesToFile File="{{outputPath}}" Lines="@(ResolvedFileToPublish->'%(FullPath)')" Overwrite="true" />
              </Target>
              <Target Name="Publish" DependsOnTargets="_HandleFileConflictsForPublish" />
            </Project>
            """);

        var result = await ProcessRunner.RunAsync(new ProcessRunOptions(
            "dotnet", stagingDirectory, "msbuild", projectPath, "-target:Publish", "-nologo", "-verbosity:quiet",
            $"-property:PublishSingleFile={singleFile}"));
        Assert.True(result.ExitCode == 0, $"MSBuild failed.{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}{result.StandardError}");

        string[] expectedAssets = singleFile
            ? [managedAsset, nativeAsset, managedHost, Path.Join(stagingDirectory, "inbox", "fr", "PresentationFramework.dll")]
            : [nativeAsset, managedHost, Path.Join(stagingDirectory, "inbox", "PresentationFramework.dll"), Path.Join(stagingDirectory, "inbox", "fr", "PresentationFramework.dll")];
        string[] expectedLooseFiles = singleFile ? [] : ["ijwhost.dll", "PresentationFramework.dll", "PresentationNative_cor3.dll"];
        var looseFiles = Directory.Exists(publishDirectory) ? Directory.GetFiles(publishDirectory) : [];
        Assert.Equal(
            expectedAssets.Order(StringComparer.Ordinal).Concat(expectedLooseFiles.Order(StringComparer.Ordinal)),
            File.ReadAllLines(outputPath).Order(StringComparer.Ordinal)
                .Concat(looseFiles.Select(Path.GetFileName).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void PackSymbolNuGetIncludesPortablePdbsAtMatchingRuntimePaths()
    {
        var stagingDirectory = CreateStagingDirectory();
        WritePortablePdb(stagingDirectory, "win-x64", "PresentationCore.pdb");
        WritePortablePdb(stagingDirectory, "win-x86", "PresentationCore.pdb", "net6.0");
        WriteWindowsPdb(stagingDirectory, "win-x86", "DirectWriteForwarder.pdb", "net6.0");
        var nuspecPath = NuGetPackageService.GenerateSymbolNuspec(stagingDirectory, "1.2.3");
        var outputDirectory = Path.Join(stagingDirectory, "packages");

        var packagePath = NuGetPackageService.PackSymbolNuGet(nuspecPath, outputDirectory);
        using var archive = ZipFile.OpenRead(packagePath);
        var pdbs = archive.Entries.Select(entry => entry.FullName)
            .Where(path => path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            ["runtimes/win-x64/lib/net8.0/PresentationCore.pdb", "runtimes/win-x86/lib/net6.0/PresentationCore.pdb"],
            pdbs);
    }

    [Fact]
    public void GenerateSymbolNuspecDeclaresSymbolsPackageType()
    {
        var stagingDirectory = CreateStagingDirectory();
        WritePortablePdb(stagingDirectory, "win-x64", "PresentationCore.pdb");

        var nuspecPath = NuGetPackageService.GenerateSymbolNuspec(stagingDirectory, "1.2.3");
        var document = XDocument.Load(nuspecPath);
        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        var packageType = document.Descendants(ns + "packageType").Single();

        Assert.Equal("SymbolsPackage", packageType.Attribute("name")?.Value);
    }

    [Fact]
    public void GenerateSymbolNuspecExcludesNonPortablePdbFiles()
    {
        var stagingDirectory = CreateStagingDirectory();
        WritePortablePdb(stagingDirectory, "win-x64", "Portable.pdb");
        WriteWindowsPdb(stagingDirectory, "win-x64", "Windows.pdb");

        var nuspecPath = NuGetPackageService.GenerateSymbolNuspec(stagingDirectory, "1.2.3");
        var document = XDocument.Load(nuspecPath);
        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        var targets = document.Descendants(ns + "file")
            .Select(element => element.Attribute("target")?.Value
                ?? throw new InvalidDataException("Symbol file target is missing"))
            .ToArray();

        Assert.Equal([@"runtimes\win-x64\lib\net8.0"], targets);
    }

    [Fact]
    public void GenerateSymbolNuspecThrowsWhenNoPortablePdbFilesExist()
    {
        var stagingDirectory = CreateStagingDirectory();
        WriteWindowsPdb(stagingDirectory, "win-x64", "Windows.pdb");

        Assert.Throws<InvalidOperationException>(() =>
            NuGetPackageService.GenerateSymbolNuspec(stagingDirectory, "1.2.3"));
    }

    [Fact]
    public void CreateAllSymbolsArchiveIncludesPortableAndNonPortablePdbFiles()
    {
        var stagingDirectory = CreateStagingDirectory();
        WritePortablePdb(stagingDirectory, "win-x64", "PresentationCore.pdb");
        WriteWindowsPdb(stagingDirectory, "win-x86", "PresentationCore.pdb", "net6.0");
        var outputDirectory = Path.Join(Path.GetTempPath(), $"builder-symbol-output-{Guid.NewGuid():N}");

        var archivePath = NuGetPackageService.CreateAllSymbolsArchive(stagingDirectory, "1.2.3", outputDirectory);
        using var archive = ZipFile.OpenRead(archivePath);
        var entries = archive.Entries.Select(entry => entry.FullName).ToArray();

        Assert.Equal(
            [
                "net6.0/runtimes/win-x86/lib/net6.0/PresentationCore.pdb",
                "net8.0/runtimes/win-x64/lib/net8.0/PresentationCore.pdb",
            ],
            entries);
    }

    [Theory]
    [InlineData("net6.0", "win-x86")]
    [InlineData("net8.0", "win-x64")]
    public void ValidatePackageAssetsRejectsMissingFrameworkSpecificNativeDll(string framework, string rid)
    {
        var stagingDirectory = CreateStagingDirectory();
        StageBuildTools(stagingDirectory);
        var coreDlls = new[] { "WindowsBase.dll", "PresentationCore.dll", "PresentationFramework.dll" };
        foreach (var tfm in new[] { "net6.0", "net8.0" })
        {
            foreach (var dll in coreDlls)
            {
                File.WriteAllText(Path.Join(stagingDirectory, tfm, "ref", tfm, dll), dll);
            }

            foreach (var runtimeIdentifier in new[] { "win-x64", "win-x86" })
            {
                var runtimeDirectory = Path.Join(stagingDirectory, tfm, "runtimes", runtimeIdentifier);
                foreach (var dll in coreDlls.Concat(["DirectWriteForwarder.dll", "ijwhost.dll"]))
                {
                    File.WriteAllText(Path.Join(runtimeDirectory, "lib", tfm, dll), dll);
                }

                foreach (var dll in new[] { "ijwhost.dll", "PenImc_cor3.dll", "PresentationNative_cor3.dll", "wpfgfx_cor3.dll" })
                {
                    File.WriteAllText(Path.Join(runtimeDirectory, "native", dll), dll);
                }
            }
        }

        var missingDll = Path.Join(stagingDirectory, framework, "runtimes", rid, "native", "wpfgfx_cor3.dll");
        File.Delete(missingDll);

        var error = Assert.Throws<InvalidOperationException>(() => NuGetPackageService.ValidatePackageAssets(stagingDirectory));

        Assert.Contains(missingDll, error.Message, StringComparison.Ordinal);
    }

    private static void StageBuildTools(string stagingDirectory)
    {
        var toolsDirectory = Path.Join(stagingDirectory, "tools", "net8.0");
        Directory.CreateDirectory(toolsDirectory);
        File.WriteAllText(Path.Join(toolsDirectory, "PresentationBuildTasks.dll"), "build-tasks");
        File.WriteAllText(Path.Join(toolsDirectory, "PresentationBuildTasks.deps.json"), "{}");
        File.WriteAllText(Path.Join(toolsDirectory, "System.Reflection.MetadataLoadContext.dll"), "metadata-load-context");
        NuGetPackageService.GenerateBuildTransitiveFiles(stagingDirectory);
    }

    private static string CreateStagingDirectory()
    {
        var stagingDirectory = Path.Join(Path.GetTempPath(), $"builder-symbol-tests-{Guid.NewGuid():N}");
        foreach (var framework in new[] { "net6.0", "net8.0" })
        {
            Directory.CreateDirectory(Path.Join(stagingDirectory, framework, "ref", framework));
            foreach (var rid in new[] { "win-x64", "win-x86" })
            {
                Directory.CreateDirectory(Path.Join(stagingDirectory, framework, "runtimes", rid, "lib", framework));
                Directory.CreateDirectory(Path.Join(stagingDirectory, framework, "runtimes", rid, "native"));
            }
        }

        return stagingDirectory;
    }

    private static void WritePortablePdb(string stagingDirectory, string rid, string fileName, string framework = "net8.0") =>
        File.WriteAllBytes(
            Path.Join(stagingDirectory, framework, "runtimes", rid, "lib", framework, fileName),
            "BSJBportable"u8.ToArray());

    private static void WriteWindowsPdb(string stagingDirectory, string rid, string fileName, string framework = "net8.0") =>
        File.WriteAllBytes(
            Path.Join(stagingDirectory, framework, "runtimes", rid, "lib", framework, fileName),
            "Microsoft C/C++ MSF 7.00"u8.ToArray());
}

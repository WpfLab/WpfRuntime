using System.Diagnostics;

namespace WpfReorganize.Builder;

internal static class BuildService
{
    public static int Run(BuilderContext context, string version)
    {
        var startTime = Stopwatch.GetTimestamp();

        Log.Info($"=== {PackageMetadata.Id} Builder ===");
        Log.Info($"Repo root: {context.RepoRoot}");

        Log.Step("Cleaning artifacts folder...");
        CleanService.CleanArtifacts(context.ArtifactsDir);
        Directory.CreateDirectory(context.BuildLogsDir);

        Log.Step("Cleaning staging directory...");
        if (Directory.Exists(context.StagingDir))
        {
            Directory.Delete(context.StagingDir, recursive: true);
        }

        Log.Step("Building projects (x64 + x86)...");
        var msbuildExe = MsBuildService.FindMsBuild();
        Log.Info($"  MSBuild: {msbuildExe}");

        var projectsToBuild = new[]
        {
            Path.Join(context.SourceDir, "WindowsBase", "WindowsBase.csproj"),
            Path.Join(context.SourceDir, "System.Xaml", "System.Xaml.csproj"),
            Path.Join(context.SourceDir, "UIAutomation", "UIAutomationTypes", "UIAutomationTypes.csproj"),
            Path.Join(context.SourceDir, "UIAutomation", "UIAutomationProvider", "UIAutomationProvider.csproj"),
            Path.Join(context.SourceDir, "DirectWriteForwarder", "DirectWriteForwarder.vcxproj"),
            Path.Join(context.SourceDir, "PresentationCore", "PresentationCore.csproj"),
            Path.Join(context.SourceDir, "UIAutomation", "UIAutomationClient", "UIAutomationClient.csproj"),
            Path.Join
            (
                context.SourceDir, "UIAutomation", "UIAutomationClientSideProviders",
                "UIAutomationClientSideProviders.csproj"
            ),
            Path.Join(context.SourceDir, "PresentationFramework", "PresentationFramework.csproj"),
            Path.Join(context.SourceDir, "ReachFramework", "ReachFramework.csproj"),
            Path.Join(context.SourceDir, "System.Windows.Presentation", "System.Windows.Presentation.csproj"),
            Path.Join
                (context.SourceDir, "System.Windows.Input.Manipulations", "System.Windows.Input.Manipulations.csproj"),
            Path.Join(context.SourceDir, "PresentationUI", "PresentationUI.csproj"),
            Path.Join(context.SourceDir, "System.Windows.Controls.Ribbon", "System.Windows.Controls.Ribbon.csproj"),
            Path.Join(context.SourceDir, "WindowsFormsIntegration", "WindowsFormsIntegration.csproj"),
            Path.Join(context.SourceDir, "Themes", "PresentationFramework.Aero", "PresentationFramework.Aero.csproj"),
            Path.Join(context.SourceDir, "Themes", "PresentationFramework.Aero2", "PresentationFramework.Aero2.csproj"),
            Path.Join
            (
                context.SourceDir, "Themes", "PresentationFramework.AeroLite", "PresentationFramework.AeroLite.csproj"
            ),
            Path.Join
                (context.SourceDir, "Themes", "PresentationFramework.Classic", "PresentationFramework.Classic.csproj"),
            Path.Join
                (context.SourceDir, "Themes", "PresentationFramework.Fluent", "PresentationFramework.Fluent.csproj"),
            Path.Join(context.SourceDir, "Themes", "PresentationFramework.Luna", "PresentationFramework.Luna.csproj"),
            Path.Join
                (context.SourceDir, "Themes", "PresentationFramework.Royale", "PresentationFramework.Royale.csproj"),
        };

        var failedProjects = new List<string>();
        var presentationBuildTasksPath = Path.Join
            (context.SourceDir, "PresentationBuildTasks", "PresentationBuildTasks.csproj");
        if (!File.Exists(presentationBuildTasksPath))
        {
            Log.Error($"PresentationBuildTasks project not found: {presentationBuildTasksPath}");
            return 1;
        }

        var presentationBuildTasksBuilds = new[]
        {
            (OutputPlatform: "x64", TargetFramework: "net472"),
            (OutputPlatform: "x64", TargetFramework: "net6.0"),
            (OutputPlatform: "x64", TargetFramework: WpfRuntimeDefinition.DefaultTargetFramework),
            (OutputPlatform: "x86", TargetFramework: "net472"),
        };
        foreach (var build in presentationBuildTasksBuilds)
        {
            const string projectName = "PresentationBuildTasks";
            var buildName = $"{build.OutputPlatform}-{build.TargetFramework}";
            var logPath = MsBuildService.GetBuildLogPath(context.BuildLogsDir, projectName, buildName);
            var arguments = GetPresentationBuildTasksBuildArguments
            (
                presentationBuildTasksPath,
                build.OutputPlatform,
                build.TargetFramework,
                logPath
            );
            var result = ProcessRunner.Run(msbuildExe, arguments, context.RepoRoot);
            if (result.ExitCode == 0)
            {
                continue;
            }

            MsBuildService.LogBuildFailure
                (projectName, buildName, msbuildExe, arguments, context.RepoRoot, logPath, result);
            failedProjects.Add($"{projectName} ({buildName})");
        }

        if (failedProjects.Count > 0)
        {
            return 1;
        }

        foreach (var build in presentationBuildTasksBuilds)
        {
            var outputPath = GetPresentationBuildTasksOutputPath
            (
                context.ArtifactsDir,
                build.OutputPlatform,
                build.TargetFramework
            );
            if (File.Exists(outputPath))
            {
                continue;
            }

            Log.Error($"PresentationBuildTasks build succeeded but required output was not found: {outputPath}");
            return 1;
        }

        var packagePaths = NuGetPackageService.ReadPackagePaths(context.BuilderOutputDir);
        var milPackagePaths = WpfRuntimeDefinition.GetPackagePathsForFramework(packagePaths, "net8.0");
        foreach (var targetFramework in WpfRuntimeDefinition.TargetFrameworks)
        {
            var frameworkPackagePaths = WpfRuntimeDefinition.GetPackagePathsForFramework(packagePaths, targetFramework);
            if (!frameworkPackagePaths.TryGetValue("ref", out var refPackageRoot))
            {
                Log.Error($"Official reference package path not found for {targetFramework}");
                return 1;
            }

            var officialRefDir = Path.Join(refPackageRoot, "ref", targetFramework);
            if (!Directory.Exists(officialRefDir))
            {
                Log.Error($"Official ref directory not found: {officialRefDir}");
                return 1;
            }

            var packRoot = Directory.GetParent(refPackageRoot)?.Parent;
            if (packRoot is null)
            {
                Log.Error($"Invalid reference package path: {refPackageRoot}");
                return 1;
            }

            BuildRuntimeProjects(context, msbuildExe, projectsToBuild, targetFramework, packRoot.FullName, failedProjects);
            if (failedProjects.Count > 0)
            {
                return 2;
            }

            if (!StageRuntimeAssemblies(context, targetFramework, frameworkPackagePaths, milPackagePaths))
            {
                return 1;
            }
        }

        return Pack(context, version, startTime);
    }

    private static void BuildRuntimeProjects
    (
        BuilderContext context,
        string msbuildExe,
        string[] projectsToBuild,
        string targetFramework,
        string packRoot,
        List<string> failedProjects
    )
    {
        foreach (var platform in new[] { "x64", "x86" })
        {
            var buildName = $"{platform}-{targetFramework}";
            Log.Info($"  --- Building {buildName} runtime assemblies ---");

            foreach (var projectPath in projectsToBuild)
            {
                if (!File.Exists(projectPath))
                {
                    Log.Error($"Project not found: {projectPath}");
                    failedProjects.Add(projectPath);
                    return;
                }

                var projectName = Path.GetFileNameWithoutExtension(projectPath);
                var projectPlatform = platform == "x86" && Path.GetExtension(projectPath).Equals
                    (".vcxproj", StringComparison.OrdinalIgnoreCase)
                    ? "Win32"
                    : platform;
                Log.Info($"  Building {projectName} ({buildName})...");

                if (projectName == "DirectWriteForwarder")
                {
                    // Unqualified C++/CLI outputs are shared between framework builds.
                    var projectDir = Path.Join(context.ArtifactsDir, "bin", projectName);
                    foreach (var nativePlatform in platform == "x86" ? new[] { "x86", "Win32" } : [platform])
                    {
                        var outputPath = Path.Join(projectDir, nativePlatform, "Release", $"{projectName}.dll");
                        if (File.Exists(outputPath))
                        {
                            File.Delete(outputPath);
                        }
                    }
                }

                var logPath = MsBuildService.GetBuildLogPath(context.BuildLogsDir, projectName, buildName);
                var arguments = GetRuntimeBuildArguments(projectPath, projectPlatform, logPath, targetFramework, packRoot);
                var result = ProcessRunner.Run(msbuildExe, arguments, context.RepoRoot);
                if (result.ExitCode == 0)
                {
                    continue;
                }

                MsBuildService.LogBuildFailure
                    (projectName, buildName, msbuildExe, arguments, context.RepoRoot, logPath, result);
                failedProjects.Add($"{projectName} ({buildName})");
                return;
            }
        }
    }

    private static bool StageRuntimeAssemblies
        (BuilderContext context, string targetFramework, Dictionary<string, string> packagePaths,
            IReadOnlyDictionary<string, string> milPackagePaths)
    {
        var frameworkStagingDir = Path.Join(context.StagingDir, targetFramework);
        Log.Step($"Collecting {targetFramework} reference assemblies...");
        var referenceDlls = AssemblyCollector.CollectReferenceDlls(context.RepoRoot, context.ArtifactsDir, targetFramework);
        if (referenceDlls.Count == 0)
        {
            Log.Error($"No reference assemblies found for {targetFramework}; please check build artifacts");
            return false;
        }

        var refDir = Path.Join(frameworkStagingDir, "ref", targetFramework);
        Directory.CreateDirectory(refDir);
        foreach (var (name, sourcePath) in referenceDlls)
        {
            File.Copy(sourcePath, Path.Join(refDir, name), overwrite: true);
            Log.Info($"  {targetFramework}/ref/{targetFramework}/{name}");
        }

        Log.Step($"Collecting {targetFramework} architecture-specific runtime assemblies...");
        foreach (var (rid, platform) in new[] { ("win-x64", "x64"), ("win-x86", "x86") })
        {
            var runtimeDlls = AssemblyCollector.CollectRuntimeDlls
                (context.RepoRoot, context.ArtifactsDir, platform, targetFramework);
            if (runtimeDlls.Count == 0)
            {
                Log.Error($"No runtime assemblies found for {targetFramework}/{rid}; please check build artifacts");
                return false;
            }

            try
            {
                AssemblyCollector.ValidateRuntimeAssemblyVersions
                    (runtimeDlls, PackageMetadata.RuntimeAssemblyVersion, $"{targetFramework}/{rid}");
            }
            catch (InvalidOperationException exception)
            {
                Log.Error(exception.Message);
                return false;
            }

            var runtimeLibDir = Path.Join(frameworkStagingDir, "runtimes", rid, "lib", targetFramework);
            Directory.CreateDirectory(runtimeLibDir);
            foreach (var (name, sourcePath) in runtimeDlls)
            {
                File.Copy(sourcePath, Path.Join(runtimeLibDir, name), overwrite: true);
                Log.Info($"  {targetFramework}/runtimes/{rid}/lib/{targetFramework}/{name}");

                var pdbSourcePath = AssemblyCollector.GetPdbPath(sourcePath);
                if (pdbSourcePath is null)
                {
                    continue;
                }

                var pdbName = Path.GetFileName(pdbSourcePath);
                File.Copy(pdbSourcePath, Path.Join(runtimeLibDir, pdbName), overwrite: true);
                Log.Info($"  {targetFramework}/runtimes/{rid}/lib/{targetFramework}/{pdbName} (symbols)");
            }
        }

        Log.Step($"Collecting {targetFramework} native DLLs...");
        foreach (var rid in new[] { "win-x64", "win-x86" })
        {
            if (!packagePaths.TryGetValue(rid, out var packageRoot) ||
                !Directory.Exists(Path.Join(packageRoot, "runtimes", rid, "native")))
            {
                Log.Error($"Official native assets not found for {targetFramework}/{rid}");
                return false;
            }

            var runtimeDir = Path.Join(frameworkStagingDir, "runtimes", rid);
            var nativeDir = Path.Join(runtimeDir, "native");
            if (!milPackagePaths.TryGetValue(rid, out var milPackageRoot))
            {
                Log.Error($"Official .NET 8 MIL package not found for {rid}");
                return false;
            }

            NuGetPackageService.CopyNativeDllsFromPackage(packagePaths, rid, nativeDir, milPackageRoot);
            NuGetPackageService.CopyIjwHostFromPackage
                (packagePaths, rid, nativeDir, Path.Join(runtimeDir, "lib", targetFramework));
        }

        return true;
    }

    private static int Pack(BuilderContext context, string version, long startTime)
    {
        Log.Info("All projects built successfully");

        Log.Step("Comparing against official Microsoft.WindowsDesktop.App.Ref...");
        CompareService.Run(context, reportOnly: true);

        Log.Step("Generating .nuspec and packing...");
        Log.Info($"  Package version: {version}");
        try
        {
            var presentationBuildTasksOutputDir = Path.GetDirectoryName
            (
                GetPresentationBuildTasksOutputPath(context.ArtifactsDir, "x64", "net8.0")
            )!;
            NuGetPackageService.CopyPresentationBuildTasks(presentationBuildTasksOutputDir, context.StagingDir);
            NuGetPackageService.GenerateBuildTransitiveFiles(context.StagingDir);
            NuGetPackageService.ValidatePackageAssets(context.StagingDir);
        }
        catch (InvalidOperationException exception)
        {
            Log.Error(exception.Message);
            return 1;
        }

        var runtimePackageDependencies = NuGetPackageService.ReadRuntimePackageDependencies(context.RepoRoot);
        var readmePath = Path.Join(context.RepoRoot, "README.md");
        var nuspecPath = NuGetPackageService.GenerateNuspec
            (context.StagingDir, version, runtimePackageDependencies, readmePath);
        var symbolNuspecPath = NuGetPackageService.GenerateSymbolNuspec(context.StagingDir, version);
        var nupkgPath = NuGetPackageService.PackNuGet(nuspecPath, context.NupkgOutputDir);
        var snupkgPath = NuGetPackageService.PackSymbolNuGet(symbolNuspecPath, context.NupkgOutputDir);
        var allSymbolsArchivePath = NuGetPackageService.CreateAllSymbolsArchive
            (context.ArtifactsDir, version, context.NupkgOutputDir);

        var elapsed = Stopwatch.GetElapsedTime(startTime);
        Log.Info("========================================");
        Log.Info($"Build complete! Elapsed: {elapsed.TotalSeconds:F1}s");
        Log.Info($"NuGet package: {nupkgPath}");
        Log.Info($"NuGet symbol package: {snupkgPath}");
        Log.Info($"All-symbols archive: {allSymbolsArchivePath}");
        return 0;
    }

    internal static string GetRuntimeBuildArguments
    (
        string projectPath,
        string platform,
        string logPath,
        string targetFramework = WpfRuntimeDefinition.DefaultTargetFramework,
        string? packRoot = null
    ) =>
        $"\"{projectPath}\" -restore /p:Configuration=Release /p:Platform={platform} /p:WpfRuntimeAssemblyVersion={PackageMetadata.RuntimeAssemblyVersion} /p:DebugSymbols=true /p:DebugType=portable /p:WpfRuntimePinFrameworkPacks=true /p:WpfRuntimePackRoot=\"{packRoot}\" /p:WpfRuntimeTargetFramework={targetFramework} /p:UsePrebuiltPresentationBuildTasks=true /p:BuildPresentationBuildTasksOnDemand=false /m:1 /nr:false /v:minimal /clp:ErrorsOnly{MsBuildService.GetFileLoggerArguments(logPath)}";

    internal static string GetPresentationBuildTasksBuildArguments
    (
        string projectPath,
        string outputPlatform,
        string targetFramework,
        string logPath
    )
    {
        var runtimeFramework = targetFramework == "net472" ? WpfRuntimeDefinition.DefaultTargetFramework : targetFramework;
        return $"\"{projectPath}\" -restore /p:Configuration=Release /p:Platform=x64 /p:WpfNativePlatform={outputPlatform} /p:TargetFramework={targetFramework} /p:WpfRuntimeTargetFramework={runtimeFramework} /p:WpfRuntimePinFrameworkPacks=true /m:1 /nr:false /v:minimal /clp:ErrorsOnly{MsBuildService.GetFileLoggerArguments(logPath)}";
    }

    internal static string GetPresentationBuildTasksOutputPath
    (
        string artifactsDir,
        string outputPlatform,
        string targetFramework
    ) =>
        Path.Join
        (
            artifactsDir,
            "bin",
            "PresentationBuildTasks",
            outputPlatform,
            "Release",
            targetFramework,
            "PresentationBuildTasks.dll"
        );
}
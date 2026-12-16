using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace WpfReorganize.Builder;

internal static class PackageTestService
{
    private static readonly string[] RuntimeIdentifiers = ["win-x86", "win-x64"];

    public static int Run(BuilderContext context, string? packageArg)
    {
        var packagePath = ResolvePackagePath(context.NupkgOutputDir, packageArg);
        var packageVersion = ReadPackageVersion(packagePath);
        var testRoot = Path.Join
        (
            Path.GetDirectoryName(context.NupkgOutputDir)!,
            "package-tests",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]
        );
        Directory.CreateDirectory(testRoot);
        var packageSourceDir = Path.Join(testRoot, "packages");
        Directory.CreateDirectory(packageSourceDir);
        File.Copy(packagePath, Path.Join(packageSourceDir, Path.GetFileName(packagePath)), overwrite: true);
        var extractedPackageDir = Path.Join(testRoot, "extracted-package");
        ZipFile.ExtractToDirectory(packagePath, extractedPackageDir);
        var runtimePackageDependencies = NuGetPackageService.ReadRuntimePackageDependencies(context.RepoRoot);
        ValidatePackageDependencies(packagePath, runtimePackageDependencies, PackageMetadata.TargetFrameworks);

        WritePackageTestGlobalJson(testRoot);
        var nugetConfigPath = WritePackageTestNuGetConfig(testRoot, packageSourceDir);
        var testProjects = CreatePackageTestProjects(context.RepoRoot, testRoot, packageVersion);

        Log.Info($"NuGet package: {packagePath}");
        Log.Info($"Package version: {packageVersion}");
        Log.Info($"Test directory: {testRoot}");
        Log.Info($"NuGet configuration: {nugetConfigPath}");
        foreach (var testProject in testProjects)
        {
            Log.Info($"Test project: {testProject.Name} ({string.Join(", ", testProject.TargetFrameworks)})");
        }

        var restorePackagesDir = Path.Join(testRoot, "restore-packages");
        foreach (var testProject in testProjects)
        foreach (var rid in RuntimeIdentifiers)
        {
            // Build the outer project so each RID exercises all inner builds in one invocation.
            Log.Step($"Building {testProject.Name} for {rid}...");
            var arguments = GetBuildArguments(testProject.ProjectPath, null, rid, nugetConfigPath, restorePackagesDir);
            RunRequired("dotnet", arguments, Path.GetDirectoryName(testProject.ProjectPath)!,
                $"Package test build failed for {testProject.Name} ({rid})");

            foreach (var targetFramework in testProject.TargetFrameworks)
            {
                ValidatePackageTest(testProject, targetFramework, rid, extractedPackageDir, runtimePackageDependencies);
            }
        }

        Log.Info
        (
            "Package build and runtime validation passed for all projects, target frameworks, and runtime identifiers."
        );

        return 0;
    }

    private static void ValidatePackageTest
    (
        PackageTestProject testProject,
        string targetFramework,
        string rid,
        string extractedPackageDir,
        IReadOnlyList<PackageDependency> runtimePackageDependencies
    )
    {
        var projectDirectory = Path.GetDirectoryName(testProject.ProjectPath)!;
        var outputDir = Path.Join(projectDirectory, "bin", "Release", targetFramework, rid);
        ValidatePublishedPackageDlls(extractedPackageDir, outputDir, rid, testProject.Name, targetFramework);
        ValidatePublishedFrameworkDependencies(outputDir, testProject.Name, targetFramework, rid);
        ValidatePublishedRuntimeDependencies(outputDir, testProject.Name, targetFramework, rid);
        ValidateRestoredPackageDependencies
        (
            Path.Join(projectDirectory, "obj", "project.assets.json"),
            runtimePackageDependencies,
            testProject.Name,
            targetFramework,
            rid
        );
        RunBuiltPackageProbe(testProject.Name, targetFramework, rid, outputDir);
    }

    private static void ValidatePackageDependencies
    (
        string packagePath,
        IReadOnlyList<PackageDependency> expectedDependencies,
        IReadOnlyList<string> targetFrameworks
    )
    {
        using var archive = ZipFile.OpenRead(packagePath);
        var nuspecEntry = archive.Entries.SingleOrDefault
                          (entry =>
                              entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)
                          )
                          ?? throw new InvalidOperationException
                              ($"Package does not contain a .nuspec file: {packagePath}");

        using var stream = nuspecEntry.Open();
        var document = XDocument.Load(stream);
        var dependencyGroups = document
            .Descendants()
            .Where(element => element.Name.LocalName == "group")
            .ToList();

        foreach (var targetFramework in targetFrameworks)
        {
            var group = dependencyGroups.SingleOrDefault
            (element =>
                string.Equals
                    ((string?)element.Attribute("targetFramework"), targetFramework, StringComparison.OrdinalIgnoreCase)
            );
            if (group is null)
            {
                throw new InvalidOperationException($"Package dependency group is missing for {targetFramework}");
            }

            foreach (var expectedDependency in expectedDependencies)
            {
                var dependency = group
                    .Elements()
                    .SingleOrDefault
                    (element =>
                        element.Name.LocalName == "dependency" &&
                        string.Equals
                        (
                            (string?)element.Attribute("id"), expectedDependency.Id, StringComparison.OrdinalIgnoreCase
                        )
                    );
                var actualVersion = (string?)dependency?.Attribute("version");
                var expectedVersionRange = $"[{expectedDependency.Version}, )";
                if (!string.Equals(actualVersion, expectedDependency.Version, StringComparison.Ordinal) &&
                    !string.Equals
                    (
                        RemoveWhitespace(actualVersion), RemoveWhitespace(expectedVersionRange),
                        StringComparison.Ordinal
                    ))
                {
                    throw new InvalidOperationException
                    (
                        $"Package dependency '{expectedDependency.Id}' for {targetFramework} must be {expectedDependency.Version} or {expectedVersionRange}, actual: {actualVersion ?? "missing"}"
                    );
                }
            }
        }

        Log.Info
            ($"Validated {expectedDependencies.Count} package dependencies for {string.Join(", ", targetFrameworks)}");
    }

    internal static void ValidatePublishedPackageDlls
    (
        string extractedPackageDir,
        string publishDir,
        string rid,
        string projectName,
        string targetFramework
    )
    {
        var assetFramework = targetFramework switch
        {
            "net6.0-windows" => "net6.0",
            "net8.0-windows" or "net9.0-windows" => "net8.0",
            _ => throw new ArgumentOutOfRangeException(nameof(targetFramework), targetFramework, null),
        };
        var expectedDirectories = new[]
        {
            Path.Join(extractedPackageDir, "runtimes", rid, "lib", assetFramework),
            Path.Join(extractedPackageDir, "native", assetFramework, rid),
            Path.Join(extractedPackageDir, "runtimes", rid, "native"),
        };
        foreach (var directory in expectedDirectories)
        {
            if (!Directory.Exists(directory))
            {
                throw new InvalidOperationException
                    ($"Expected package asset directory was not found for {rid}: {directory}");
            }
        }

        var runtimeLibDirectory = expectedDirectories[0];
        var nativeDirectory = expectedDirectories[1];
        var milPath = Path.Join(expectedDirectories[2], PackageMetadata.MilFileName);
        if (!File.Exists(milPath))
        {
            throw new InvalidOperationException($"Expected native MIL package asset was not found for {rid}: {milPath}");
        }

        var expectedFileGroups = expectedDirectories
            .SelectMany(directory => Directory.GetFiles(directory, "*.dll"))
            .GroupBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToList();
        var unexpectedDuplicateFileNames = expectedFileGroups
            .Where
            (group => group.Count() > 1 && !string.Equals
                (group.Key, "ijwhost.dll", StringComparison.OrdinalIgnoreCase)
            )
            .Select(group => group.Key)
            .ToList();
        if (unexpectedDuplicateFileNames.Count > 0)
        {
            throw new InvalidOperationException
            (
                $"Package contains duplicate DLL file names for {rid}: {string.Join(", ", unexpectedDuplicateFileNames)}"
            );
        }

        var ijwHostFiles = expectedFileGroups
            .SingleOrDefault(group => string.Equals(group.Key, "ijwhost.dll", StringComparison.OrdinalIgnoreCase))?
            .ToList() ?? [];
        var expectedIjwHostFiles = new[]
        {
            Path.Join(runtimeLibDirectory, "ijwhost.dll"),
            Path.Join(nativeDirectory, "ijwhost.dll"),
        };
        if (ijwHostFiles.Count != expectedIjwHostFiles.Length ||
            expectedIjwHostFiles.Any
                (expectedPath => !ijwHostFiles.Contains(expectedPath, StringComparer.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException
            (
                $"Package must contain ijwhost.dll in both runtime lib and native directories for {rid}"
            );
        }

        if (!ComputeSha256(expectedIjwHostFiles[0]).SequenceEqual(ComputeSha256(expectedIjwHostFiles[1])))
        {
            throw new InvalidOperationException($"Package contains different ijwhost.dll binaries for {rid}");
        }

        var expectedDlls = expectedFileGroups.ToDictionary
        (
            group => group.Key,
            group => string.Equals(group.Key, "ijwhost.dll", StringComparison.OrdinalIgnoreCase)
                ? expectedIjwHostFiles[0]
                : group.Single(),
            StringComparer.OrdinalIgnoreCase
        );

        if (expectedDlls.Count == 0)
        {
            throw new InvalidOperationException($"No expected DLLs were found in the package for {rid}");
        }

        foreach (var (fileName, expectedPath) in expectedDlls)
        {
            var actualPath = Path.Join(publishDir, fileName);
            if (!File.Exists(actualPath))
            {
                throw new InvalidOperationException
                    ($"Published package DLL is missing for {projectName} ({targetFramework}/{rid}): {actualPath}");
            }

            var expectedHash = ComputeSha256(expectedPath);
            var actualHash = ComputeSha256(actualPath);
            if (!expectedHash.SequenceEqual(actualHash))
            {
                throw new InvalidOperationException
                (
                    $"Published package DLL does not match the {rid} package asset for {projectName} ({targetFramework}): {fileName}. " +
                    $"Expected {Convert.ToHexString(expectedHash)} from {expectedPath}; actual {Convert.ToHexString(actualHash)} from {actualPath}"
                );
            }
        }

        Log.Info($"Validated {expectedDlls.Count} package DLLs for {projectName} ({targetFramework}/{rid})");
    }

    internal static void ValidatePublishedFrameworkDependencies
    (
        string publishDir,
        string projectName,
        string targetFramework,
        string rid
    )
    {
        var runtimeConfigPath = Path.Join(publishDir, $"{projectName}.runtimeconfig.json");
        if (!File.Exists(runtimeConfigPath))
        {
            throw new InvalidOperationException($"Published runtime configuration is missing: {runtimeConfigPath}");
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(runtimeConfigPath));
        var runtimeOptions = document.RootElement.GetProperty("runtimeOptions");
        var frameworkNames = new List<string>();
        if (runtimeOptions.TryGetProperty("framework", out var framework))
        {
            frameworkNames.Add(framework.GetProperty("name").GetString() ?? string.Empty);
        }

        if (runtimeOptions.TryGetProperty("frameworks", out var frameworks))
        {
            frameworkNames.AddRange
            (
                frameworks.EnumerateArray().Select
                (item =>
                    item.GetProperty("name").GetString() ?? string.Empty
                )
            );
        }

        if (runtimeOptions.TryGetProperty("includedFrameworks", out var includedFrameworks))
        {
            frameworkNames.AddRange
            (
                includedFrameworks.EnumerateArray().Select
                (item =>
                    item.GetProperty("name").GetString() ?? string.Empty
                )
            );
        }

        if (!frameworkNames.Contains("Microsoft.NETCore.App", StringComparer.Ordinal))
        {
            throw new InvalidOperationException
            (
                $"Published application must retain Microsoft.NETCore.App for {projectName} ({targetFramework}/{rid})."
            );
        }

        var windowsDesktopFramework = frameworkNames.FirstOrDefault
        (name =>
            name.StartsWith("Microsoft.WindowsDesktop.App", StringComparison.Ordinal)
        );
        if (windowsDesktopFramework is null)
        {
            throw new InvalidOperationException
            (
                $"Published application must retain Microsoft.WindowsDesktop.App for {projectName} ({targetFramework}/{rid})."
            );
        }

        Log.Info
        (
            $"Validated framework dependencies for {projectName} ({targetFramework}/{rid}): {string.Join(", ", frameworkNames)}"
        );
    }

    internal static void ValidatePublishedRuntimeDependencies
    (
        string publishDir,
        string projectName,
        string targetFramework,
        string rid
    )
    {
        var depsPath = Path.Join(publishDir, $"{projectName}.deps.json");
        if (!File.Exists(depsPath))
        {
            throw new InvalidOperationException($"Published dependency manifest is missing: {depsPath}");
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(depsPath));
        var containsDirectWriteForwarder = document.RootElement
            .GetProperty("targets")
            .EnumerateObject()
            .SelectMany(target => target.Value.EnumerateObject())
            .Any
            (library =>
                library.Value.TryGetProperty("runtime", out var runtimeAssets) &&
                runtimeAssets.EnumerateObject().Any
                (asset =>
                    string.Equals
                        (Path.GetFileName(asset.Name), "DirectWriteForwarder.dll", StringComparison.OrdinalIgnoreCase)
                )
            );

        if (!containsDirectWriteForwarder)
        {
            throw new InvalidOperationException
            (
                $"Published dependency manifest must contain DirectWriteForwarder.dll for {projectName} ({targetFramework}/{rid}); " +
                "copying the file without registering it as a runtime asset does not override host assembly resolution."
            );
        }

        var root = document.RootElement;
        var activeTarget = root.TryGetProperty("runtimeTarget", out var runtimeTarget) &&
            runtimeTarget.TryGetProperty("name", out var targetName) ? targetName.GetString() : null;
        var milAsset = $"runtimes/{rid}/native/{PackageMetadata.MilFileName}";
        var containsNativeMil = activeTarget is not null && root.GetProperty("targets").TryGetProperty(activeTarget, out var target) &&
            target.EnumerateObject().Any(library =>
                library.Name.StartsWith($"{PackageMetadata.Id}/", StringComparison.OrdinalIgnoreCase) &&
                ((library.Value.TryGetProperty("native", out var nativeAssets) && nativeAssets.TryGetProperty(milAsset, out _)) ||
                 (library.Value.TryGetProperty("runtimeTargets", out var runtimeTargets) &&
                  runtimeTargets.TryGetProperty(milAsset, out var asset) &&
                  asset.GetProperty("assetType").GetString() == "native" && asset.GetProperty("rid").GetString() == rid)));
        if (!containsNativeMil)
        {
            throw new InvalidOperationException
                ($"Published dependency manifest must contain {milAsset} as a native asset of {PackageMetadata.Id} for {projectName} ({targetFramework}/{rid})");
        }

        Log.Info($"Validated DirectWriteForwarder and MIL runtime dependencies for {projectName} ({targetFramework}/{rid})");
    }

    internal static void ValidateRestoredPackageDependencies
    (
        string assetsPath,
        IReadOnlyList<PackageDependency> expectedDependencies,
        string projectName,
        string targetFramework,
        string rid
    )
    {
        if (!File.Exists(assetsPath))
        {
            throw new InvalidOperationException($"Package restore assets are missing: {assetsPath}");
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(assetsPath));
        var libraries = document.RootElement.GetProperty("libraries");
        foreach (var dependency in expectedDependencies)
        {
            var libraryName = $"{dependency.Id}/{dependency.Version}";
            if (!libraries.TryGetProperty(libraryName, out var library) ||
                !library.TryGetProperty("type", out var type) ||
                !string.Equals(type.GetString(), "package", StringComparison.Ordinal))
            {
                throw new InvalidOperationException
                (
                    $"NuGet dependency was not restored for {projectName} ({targetFramework}/{rid}): {libraryName}"
                );
            }
        }

        Log.Info
        (
            $"Validated {expectedDependencies.Count} restored NuGet dependencies for {projectName} ({targetFramework}/{rid})"
        );
    }

    private static byte[] ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    private static void RunBuiltPackageProbe
        (string projectName, string targetFramework, string rid, string outputDir)
    {
        var executablePath = Path.Join(outputDir, $"{projectName}.exe");
        if (!File.Exists(executablePath))
        {
            throw new InvalidOperationException($"Built package test executable was not found: {executablePath}");
        }

        Log.Info($"Running framework-dependent apphost for {projectName} ({targetFramework}/{rid})...");
        var result = ProcessRunner.Run(new ProcessRunOptions(executablePath, outputDir, rid)
        {
            Timeout = TimeSpan.FromSeconds(30),
            LogPath = Path.Join(outputDir, "runtime-probe.log"),
            // An x64 SDK on PATH can also set the unqualified root. Let x86 use its own root or registration.
            EnvironmentVariables = rid == "win-x86"
                ? new Dictionary<string, string?> { ["DOTNET_ROOT"] = null }
                : new Dictionary<string, string?>(),
        });
        EnsureSuccess(result, $"Built package test failed for {projectName} ({targetFramework}/{rid})");
        if (!result.Output.Contains("WPF XAML package probe completed", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The WPF runtime probe did not complete for {projectName} ({targetFramework}/{rid}): {result.Output}");
        }

        if (!string.IsNullOrWhiteSpace(result.Output))
        {
            Log.Info(result.Output.Trim());
        }

        Log.Info($"Probe completed for {projectName} ({targetFramework}/{rid}) in {result.Elapsed.TotalSeconds:F1}s");
    }

    private static void RunRequired(string executable, string arguments, string workingDirectory, string failureMessage) =>
        EnsureSuccess(ProcessRunner.Run(executable, arguments, workingDirectory), failureMessage);

    private static void EnsureSuccess(ProcessResult result, string failureMessage)
    {
        if (result.ExitCode != 0)
        {
            Log.Error(result.Output);
            throw new InvalidOperationException($"{failureMessage} (exit code {result.ExitCode})");
        }
    }

    private static string ReadPackageVersion(string packagePath)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        var nuspecEntry = archive.Entries.SingleOrDefault
                          (entry =>
                              entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)
                          )
                          ?? throw new InvalidOperationException
                              ($"Package does not contain a .nuspec file: {packagePath}");

        using var stream = nuspecEntry.Open();
        var document = XDocument.Load(stream);
        var metadata = document.Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "metadata")
                       ?? throw new InvalidOperationException($"Package metadata was not found in {packagePath}");
        var version = metadata.Elements().SingleOrDefault(element => element.Name.LocalName == "version")?.Value;
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new InvalidOperationException($"Package version was not found in {packagePath}");
        }

        return version;
    }

    private static void WritePackageTestGlobalJson(string testRoot)
    {
        var content = """
                      {
                        "sdk": {
                          "version": "9.0.100",
                          "rollForward": "latestMajor",
                          "allowPrerelease": false
                        }
                      }
                      """;
        File.WriteAllText(Path.Join(testRoot, "global.json"), content);
    }

    private static string WritePackageTestNuGetConfig(string testRoot, string packageSourceDir)
    {
        var path = Path.Join(testRoot, "NuGet.Config");
        var content = $"""
                       <?xml version="1.0" encoding="utf-8"?>
                       <configuration>
                         <packageSources>
                           <clear />
                           <add key="package-under-test" value="{XmlEscape(packageSourceDir)}" />
                           <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
                         </packageSources>
                         <packageSourceMapping>
                           <packageSource key="package-under-test">
                             <package pattern="{PackageMetadata.Id}" />
                           </packageSource>
                           <packageSource key="nuget.org">
                             <package pattern="*" />
                           </packageSource>
                         </packageSourceMapping>
                       </configuration>
                       """;
        File.WriteAllText(path, content);
        return path;
    }

    internal static IReadOnlyList<PackageTestProject> CreatePackageTestProjects
        (string repoRoot, string testRoot, string packageVersion)
    {
        return
        [
            CreatePackageTestProject
            (
                repoRoot, testRoot, "SingleNet6", "TargetFramework", "net6.0-windows", ["net6.0-windows"],
                packageVersion
            ),
            CreatePackageTestProject
            (
                repoRoot, testRoot, "SingleNet8", "TargetFramework", "net8.0-windows", ["net8.0-windows"],
                packageVersion
            ),
            CreatePackageTestProject
            (
                repoRoot, testRoot, "SingleNet9", "TargetFramework", "net9.0-windows", ["net9.0-windows"],
                packageVersion
            ),
            CreatePackageTestProject
            (
                repoRoot, testRoot, "MultiTarget", "TargetFrameworks", "net6.0-windows;net8.0-windows;net9.0-windows",
                ["net6.0-windows", "net8.0-windows", "net9.0-windows"], packageVersion
            ),
        ];
    }

    private static PackageTestProject CreatePackageTestProject
    (
        string repoRoot,
        string testRoot,
        string name,
        string targetFrameworkPropertyName,
        string targetFrameworkPropertyValue,
        IReadOnlyList<string> targetFrameworks,
        string packageVersion
    )
    {
        var templateDir = Path.Join(repoRoot, "eng", "Builder", "PackageTestApp");
        if (!Directory.Exists(templateDir))
        {
            throw new DirectoryNotFoundException($"Package test application template was not found: {templateDir}");
        }

        var projectDir = Path.Join(testRoot, name);
        CopyPackageTestProjectTemplate(templateDir, projectDir);

        var projectPath = Path.Join(projectDir, "PackageTestApp.csproj");
        var document = XDocument.Load(projectPath);
        var propertyGroup = document.Root?.Elements("PropertyGroup").FirstOrDefault()
                            ?? throw new InvalidOperationException
                                ($"Package test project has no PropertyGroup: {projectPath}");
        propertyGroup.Element("TargetFramework")?.Remove();
        propertyGroup.Element("TargetFrameworks")?.Remove();
        propertyGroup.Add(new XElement(targetFrameworkPropertyName, targetFrameworkPropertyValue));
        propertyGroup.SetElementValue("AssemblyName", name);

        var packageReference = document
                                   .Descendants("PackageReference")
                                   .SingleOrDefault
                                   (element => string.Equals
                                       (
                                           (string?)element.Attribute("Include"), PackageMetadata.Id,
                                           StringComparison.Ordinal
                                       )
                                   )
                               ?? throw new InvalidOperationException
                                   ($"Package test project does not reference {PackageMetadata.Id}: {projectPath}");
        packageReference.SetAttributeValue("Version", $"[{packageVersion}]");
        document.Save(projectPath);

        return new PackageTestProject(name, projectPath, targetFrameworks);
    }

    private static void CopyPackageTestProjectTemplate(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var sourcePath in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(sourceDir, sourcePath);
            if (relativePath.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            {
                continue;
            }

            var destinationPath = Path.Join(destinationDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            File.Copy(sourcePath, destinationPath, overwrite: true);
        }
    }

    internal static string GetBuildArguments
    (
        string projectPath,
        string? targetFramework,
        string rid,
        string nugetConfigPath,
        string restorePackagesDir
    ) =>
        $"build \"{projectPath}\" --configuration Release --runtime {rid} --configfile \"{nugetConfigPath}\" --packages \"{restorePackagesDir}\" --nologo --property:SelfContained=false --property:WpfRuntimeReferenceDiagnostics=true --property:GenerateTemporaryTargetAssemblyDebuggingInformation=true" +
        (targetFramework is null ? string.Empty : $" --framework {targetFramework}");

    private static string XmlEscape(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    private static string RemoveWhitespace(string? value) =>
        value is null ? string.Empty : string.Concat(value.Where(character => !char.IsWhiteSpace(character)));

    private static string ResolvePackagePath(string nupkgOutputDir, string? packageArg)
    {
        if (!string.IsNullOrWhiteSpace(packageArg))
        {
            var fullPath = Path.GetFullPath(packageArg);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("NuGet package not found", fullPath);
            }

            return fullPath;
        }

        if (!Directory.Exists(nupkgOutputDir))
        {
            throw new DirectoryNotFoundException($"NuGet package output directory not found: {nupkgOutputDir}");
        }

        return Directory.GetFiles(nupkgOutputDir, $"{PackageMetadata.Id}.*.nupkg")
                   .OrderByDescending(File.GetLastWriteTimeUtc)
                   .FirstOrDefault()
               ?? throw new InvalidOperationException($"No {PackageMetadata.Id} package found in {nupkgOutputDir}");
    }
}
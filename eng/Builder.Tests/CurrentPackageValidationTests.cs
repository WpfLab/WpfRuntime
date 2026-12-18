using System.Xml.Linq;

namespace WpfReorganize.Builder.Tests;

public sealed class CurrentPackageValidationTests
{
    [Theory]
    [InlineData("net6.0-windows", "net6.0", "win-x86")]
    [InlineData("net6.0-windows", "net6.0", "win-x64")]
    [InlineData("net8.0-windows", "net8.0", "win-x86")]
    [InlineData("net8.0-windows", "net8.0", "win-x64")]
    [InlineData("net9.0-windows", "net8.0", "win-x86")]
    [InlineData("net9.0-windows", "net8.0", "win-x64")]
    public void ConsumerOutputMatchesFrameworkAndArchitectureAssets(string consumer, string assetFramework, string rid)
    {
        string root = CreateAssetLayout();
        string output = Directory.CreateDirectory(Path.Join(root, "output")).FullName;
        CopyExpectedAssets(root, output, assetFramework, rid);

        PackageTestService.ValidatePublishedPackageDlls(root, output, rid, "Probe", consumer);
    }

    [Theory]
    [InlineData("net6.0", "win-x64", "PresentationCore.dll")]
    [InlineData("net8.0", "win-x86", "PresentationNative_cor3.dll")]
    public void ConsumerOutputRejectsAssetsFromAnotherArchitectureOrFramework(string assetFramework, string rid, string fileName)
    {
        string root = CreateAssetLayout();
        string output = Directory.CreateDirectory(Path.Join(root, "output")).FullName;
        CopyExpectedAssets(root, output, assetFramework, rid);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            PackageTestService.ValidatePublishedPackageDlls(root, output, "win-x86", "Probe", "net6.0-windows"));

        Assert.Contains(fileName, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("runtimes/win-x64/native/wpfgfx_cor3.dll", "native")]
    [InlineData("runtimes/win-x86/native/wpfgfx_cor3.dll", "runtime")]
    [InlineData("native/net6.0/win-x86/wpfgfx_cor3.dll", "native")]
    public void ConsumerDepsRejectsMilWithoutMatchingNativeRuntimeAsset(string assetPath, string assetType)
    {
        string output = Directory.CreateDirectory(Path.Join(Path.GetTempPath(), $"wpf-package-deps-{Guid.NewGuid():N}")).FullName;
        File.WriteAllText(Path.Join(output, "Probe.deps.json"), $$"""
            {
              "runtimeTarget": { "name": ".NETCoreApp,Version=v6.0/win-x86" },
              "targets": {
                ".NETCoreApp,Version=v6.0/win-x86": {
                  "Probe/1.0.0": { "runtime": { "DirectWriteForwarder.dll": {} } },
                  "WpfLab.WpfRuntime/1.0.0": { "{{assetType}}": { "{{assetPath}}": {} } }
                },
                ".NETCoreApp,Version=v6.0": {
                  "WpfLab.WpfRuntime/1.0.0": { "native": { "runtimes/win-x86/native/wpfgfx_cor3.dll": {} } }
                }
              }
            }
            """);

        var error = Assert.Throws<InvalidOperationException>(() =>
            PackageTestService.ValidatePublishedRuntimeDependencies(output, "Probe", "net6.0-windows", "win-x86"));

        Assert.Contains("runtimes/win-x86/native/wpfgfx_cor3.dll", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ConsumerProjectsDeclareAllSingleAndMultiTargetFrameworks()
    {
        string root = Path.Join(Path.GetTempPath(), $"wpf-package-projects-{Guid.NewGuid():N}");
        var projects = PackageTestService.CreatePackageTestProjects(BuilderContext.Create().RepoRoot, root, "1.2.3");

        Assert.Equal(
            new[] { "SingleNet6:net6.0-windows", "SingleNet8:net8.0-windows", "SingleNet9:net9.0-windows", "MultiTarget:net6.0-windows;net8.0-windows;net9.0-windows" },
            projects.Select(project => $"{project.Name}:{ReadFrameworkDeclaration(project.ProjectPath)}"));
    }

    [Fact]
    public void MultiTargetBuildDoesNotOverrideProjectFrameworks()
    {
        string arguments = PackageTestService.GetBuildArguments("PackageTestApp.csproj", null, "win-x86", "NuGet.Config", "packages");

        Assert.DoesNotContain("--framework", arguments, StringComparison.Ordinal);
    }

    private static string? ReadFrameworkDeclaration(string projectPath)
    {
        var properties = XDocument.Load(projectPath).Descendants("PropertyGroup").First();
        return (properties.Element("TargetFramework") ?? properties.Element("TargetFrameworks"))?.Value;
    }

    private static string CreateAssetLayout()
    {
        string root = Path.Join(Path.GetTempPath(), $"wpf-package-layout-{Guid.NewGuid():N}");
        foreach (string framework in new[] { "net6.0", "net8.0" })
        foreach (string rid in new[] { "win-x86", "win-x64" })
        {
            string managed = Directory.CreateDirectory(Path.Join(root, "runtimes", rid, "lib", framework)).FullName;
            string native = Directory.CreateDirectory(Path.Join(root, "native", framework, rid)).FullName;
            File.WriteAllText(Path.Join(managed, "PresentationCore.dll"), rid);
            File.WriteAllText(Path.Join(native, "PresentationNative_cor3.dll"), framework);
            File.WriteAllText(Path.Join(managed, "ijwhost.dll"), "host");
            File.WriteAllText(Path.Join(native, "ijwhost.dll"), "host");
        }

        foreach (string rid in new[] { "win-x86", "win-x64" })
        {
            string native = Directory.CreateDirectory(Path.Join(root, "runtimes", rid, "native")).FullName;
            File.WriteAllText(Path.Join(native, "wpfgfx_cor3.dll"), rid);
        }

        return root;
    }

    private static void CopyExpectedAssets(string root, string output, string framework, string rid)
    {
        string managed = Path.Join(root, "runtimes", rid, "lib", framework);
        File.Copy(Path.Join(managed, "PresentationCore.dll"), Path.Join(output, "PresentationCore.dll"));
        File.Copy(Path.Join(managed, "ijwhost.dll"), Path.Join(output, "ijwhost.dll"));
        File.Copy(Path.Join(root, "native", framework, rid, "PresentationNative_cor3.dll"), Path.Join(output, "PresentationNative_cor3.dll"));
        File.Copy(Path.Join(root, "runtimes", rid, "native", "wpfgfx_cor3.dll"), Path.Join(output, "wpfgfx_cor3.dll"));
    }
}

namespace WpfReorganize.Builder;

internal static class PackageMetadata
{
    public const string Id = "WpfLab.WpfRuntime";
    public const string ProjectUrl = "https://github.com/WpfLab/WpfRuntime";
    internal const string MilFileName = "wpfgfx_cor3.dll";
    public const string RuntimeAssemblyVersion = "42.42.42.42424";

    public static IReadOnlyList<string> TargetFrameworks => WpfRuntimeDefinition.TargetFrameworks;
}
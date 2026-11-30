using System.Text.RegularExpressions;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// Repository-wide layout rules (FR-109), pure functions over relative paths so each rule can be shown to fail on fake input.
/// </summary>
internal static class GlobalLayoutRules
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Folders and file names of the pre-module-project layout: nested <c>Features/…/Features/</c>, <c>CommonComponents</c>,
    /// <c>Base&lt;X&gt;Endpoints.cs</c> and <c>&lt;M&gt;ModuleEndpoints.cs</c>.</summary>
    private static readonly Regex RetiredLayout = new(
        @"Features/.*/Features/|CommonComponents/|Base[A-Za-z]+Endpoints\.cs|ModuleEndpoints\.cs", RegexOptions.Compiled, RegexTimeout);

    /// <summary>Paths (relative to <c>src</c>, <c>/</c>-separated) that use a retired layout name.</summary>
    public static IReadOnlyList<string> RetiredLayoutOffenders(IEnumerable<string> relativePaths) =>
        relativePaths.Where(path => RetiredLayout.IsMatch(path)).Order(StringComparer.Ordinal).ToList();

    /// <summary>The host project folders (of <paramref name="hostProjects"/>) under <paramref name="srcFolder"/> that hold a <c>Modules</c> folder.
    /// The shared-kernel project may keep its own <c>Modules</c> folder of module abstractions; modules live in <c>src/Modules</c>.</summary>
    public static IReadOnlyList<string> HostsWithAModulesFolder(string srcFolder, IEnumerable<string> hostProjects) =>
        hostProjects
            .Where(project => Directory.Exists(Path.Combine(srcFolder, project, "Modules")))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Every source-controlled-looking file under <paramref name="srcFolder"/> (build output, dependencies and the PWA excluded), relative and <c>/</c>-separated.</summary>
    public static IEnumerable<string> ProductionFiles(string srcFolder) =>
        Directory.EnumerateFiles(srcFolder, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(srcFolder, path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(segment => segment is "bin" or "obj" or "node_modules")
                && !path.StartsWith("Birrapoint.Web/", StringComparison.OrdinalIgnoreCase));
}

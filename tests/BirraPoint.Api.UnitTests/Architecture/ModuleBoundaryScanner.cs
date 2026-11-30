using System.Text.RegularExpressions;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>Members: <c>using:&lt;namespace below the module&gt;</c>, <c>fqn:&lt;name below the module&gt;</c>, <c>dbcontext:&lt;context type&gt;</c> or the DbSet name.</summary>
internal sealed record Violation(string File, string Module, IReadOnlySet<string> Members);

/// <summary>Source scanner behind <see cref="ModuleBoundaryTests"/>; kept separate so it can be unit-tested on snippets.</summary>
internal static class ModuleBoundaryScanner
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Module names the regexes below recognise; a test keeps it equal to the modules found under <c>src/Modules</c>.</summary>
    public static readonly string[] KnownModules = ["Catalog", "Organization", "Judging", "Publication"];

    private static readonly string ModuleAlternation = string.Join('|', KnownModules);

    // A module is the namespace BirraPoint.<Module>; BirraPoint.Contracts.<Module> is the shared contracts project, never a module.
    private static readonly Regex UsingRegex = new(
        @"^[ \t]*(?:global[ \t]+)?using[ \t]+(?:static[ \t]+)?(?:\w+[ \t]*=[ \t]*)?(?:global::)?BirraPoint\.(?<module>" + ModuleAlternation + @")(?<rest>(?:\.\w+)*)[ \t]*;",
        RegexOptions.Multiline | RegexOptions.Compiled, RegexTimeout);

    private static readonly Regex QualifiedNameRegex = new(
        @"(?<![\w.])(?:global::)?BirraPoint\.(?<module>" + ModuleAlternation + @")(?<rest>(?:\.\w+)*)",
        RegexOptions.Compiled, RegexTimeout);

    /// <summary>A module's own data context type name; another module's (or any module's, from the kernel) is a violation.</summary>
    private static readonly Regex ModuleDbContextRegex = new(
        @"\b(?<module>" + ModuleAlternation + @")DbContext\b", RegexOptions.Compiled, RegexTimeout);

    private static readonly Regex BlockComment = new(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled, RegexTimeout);

    private static readonly Regex LineComment = new(@"//.*$", RegexOptions.Multiline | RegexOptions.Compiled, RegexTimeout);

    private static readonly Regex NamespaceDeclaration = new(
        @"^[ \t]*namespace[ \t]+[\w.]+", RegexOptions.Multiline | RegexOptions.Compiled, RegexTimeout);

    /// <summary>Violations in every source of one module project folder (own module = <paramref name="module"/>).</summary>
    public static List<Violation> ScanModuleFolder(string module, string folder, IReadOnlyDictionary<string, string> dbSets) =>
        ArchitectureScope.SourceFiles(folder)
            .SelectMany(f => Scan($"{module}/{f.Relative}", f.Source, module, dbSets))
            .ToList();

    /// <summary>Violations in every source of a kernel folder (shared kernel, contracts, host support code): no module may be referenced.</summary>
    public static List<Violation> ScanKernelFolder(string folder, IReadOnlyDictionary<string, string> dbSets) =>
        ArchitectureScope.SourceFiles(folder)
            .SelectMany(f => Scan($"{Path.GetFileName(folder)}/{f.Relative}", f.Source, ownModule: null, dbSets))
            .ToList();

    /// <summary>Files of a module folder whose code mentions <paramref name="forbiddenNamespace"/>, comments ignored.</summary>
    public static List<string> FilesReferencing(string folder, string forbiddenNamespace) =>
        ArchitectureScope.SourceFiles(folder)
            .Where(f => StripComments(f.Source).Contains(forbiddenNamespace, StringComparison.Ordinal))
            .Select(f => $"{Path.GetFileName(folder)}/{f.Relative}")
            .Order(StringComparer.Ordinal)
            .ToList();

    public static string StripComments(string source) =>
        LineComment.Replace(BlockComment.Replace(source, string.Empty), string.Empty);

    /// <summary>Violations in one file. <paramref name="ownModule"/> is null for kernel code (any module reference is
    /// foreign); <paramref name="dbSets"/> maps DbSet property name to owning module.</summary>
    public static IEnumerable<Violation> Scan(string relative, string source, string? ownModule, IReadOnlyDictionary<string, string> dbSets)
    {
        source = StripComments(source);

        foreach (Match match in UsingRegex.Matches(source))
        {
            var module = match.Groups["module"].Value;
            var rest = match.Groups["rest"].Value;
            if (module != ownModule)
            {
                yield return new Violation(relative, module, new HashSet<string> { $"using:{rest.TrimStart('.')}" });
            }
        }

        var code = NamespaceDeclaration.Replace(UsingRegex.Replace(source, string.Empty), string.Empty);
        foreach (Match match in QualifiedNameRegex.Matches(code))
        {
            var module = match.Groups["module"].Value;
            var rest = match.Groups["rest"].Value;
            if (module != ownModule)
            {
                yield return new Violation(relative, module, new HashSet<string> { $"fqn:{rest.TrimStart('.')}" });
            }
        }

        foreach (Match match in ModuleDbContextRegex.Matches(code))
        {
            var module = match.Groups["module"].Value;
            if (module != ownModule)
            {
                yield return new Violation(relative, module, new HashSet<string> { $"dbcontext:{match.Value}" });
            }
        }

        foreach (var (name, module) in dbSets)
        {
            if (module != ownModule
                && Regex.IsMatch(source, $@"\b\w*(?:[dD]bContext|[dD]b|[cC]ontext|[cC]tx)\s*\.\s*{name}\b", RegexOptions.None, RegexTimeout))
            {
                yield return new Violation(relative, module, new HashSet<string> { name });
            }
        }
    }
}

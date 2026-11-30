namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// Every module project under <c>src/Modules</c> (discovered from the file system, so a new module is covered without
/// editing a list) and the aggregates whose state is protected (FR-102, FR-104, FR-105, FR-109).
/// </summary>
internal static class ArchitectureScope
{
    /// <summary>Module names (<c>Catalog</c>, <c>Judging</c>, …); the project is <c>BirraPoint.&lt;name&gt;</c> under <c>src/Modules</c>.</summary>
    public static string[] Modules => _modules ??= DiscoverModules();

    private static string[]? _modules;

    /// <summary>The host project's assembly (and root namespace) name, whatever the host project is called.</summary>
    public static string HostName { get; } = typeof(Program).Assembly.GetName().Name!;

    /// <summary>The host project folder under <c>src</c>.</summary>
    public static string HostFolder => Path.Combine(RepositoryRoot, "src", HostName);

    /// <summary>Full type names of aggregates that must expose no public setter on their state.</summary>
    public static readonly string[] ProtectedAggregates =
    [
        "BirraPoint.Judging.Domain.Evaluation",
        "BirraPoint.Judging.Domain.TastingTable",
        "BirraPoint.Judging.Domain.TableJudge",
        "BirraPoint.Judging.Domain.TableSample",
        "BirraPoint.Judging.Domain.DiscrepancyAlert",
        "BirraPoint.Organization.Domain.Competition",
    ];

    /// <summary>Per protected aggregate (full type name), the public methods through which its state changes, e.g.
    /// <c>["Module.Domain.Evaluation"] = ["Submit", "Adjust"]</c>. Every <see cref="ProtectedAggregates"/> entry needs one.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> RequiredAggregateMethods = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["BirraPoint.Judging.Domain.Evaluation"] = ["Submit", "Adjust", "Correct", "Reopen", "Lock"],
        ["BirraPoint.Judging.Domain.TastingTable"] = ["Rename", "Assign", "RemoveJudges", "EnsureAcceptsEvaluations", "EnsureNotClosed", "FixOrder", "Close"],
        ["BirraPoint.Judging.Domain.TableJudge"] = ["Remove"],
        ["BirraPoint.Judging.Domain.TableSample"] = ["Sequence"],
        ["BirraPoint.Judging.Domain.DiscrepancyAlert"] = ["Resolve"],
        ["BirraPoint.Organization.Domain.Competition"] = ["ChangeState", "Update", "SetCategories"],
    };

    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string ModuleFolder(string module) => Path.Combine(RepositoryRoot, "src", "Modules", $"BirraPoint.{module}");

    private static string[] DiscoverModules() =>
        Directory.GetDirectories(Path.Combine(RepositoryRoot, "src", "Modules"), "BirraPoint.*")
            .Select(dir => Path.GetFileName(dir)["BirraPoint.".Length..])
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>Production sources (<c>*.cs</c>, build output excluded) under <paramref name="folder"/>, with the path relative to it.</summary>
    public static IEnumerable<(string Relative, string Source)> SourceFiles(string folder) =>
        Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Select(path => (Relative: Path.GetRelativePath(folder, path).Replace('\\', '/'), path))
            .Where(f => !f.Relative.StartsWith("obj/", StringComparison.Ordinal) && !f.Relative.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.Relative, File.ReadAllText(f.path)));

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BirraPoint.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir.FullName;
    }
}

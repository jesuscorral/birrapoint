namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// The modules already extracted into their own project and the aggregates whose state is protected (FR-102, FR-104,
/// FR-105, FR-109). Both lists start empty: each module's extraction adds its name here in the same change that moves it,
/// and the final change replaces the list with "every module".
/// </summary>
internal static class ArchitectureScope
{
    /// <summary>Module names (<c>Catalog</c>, <c>Judging</c>, …); the project is <c>BirraPoint.&lt;name&gt;</c> under <c>src/Modules</c>.</summary>
    public static readonly string[] MigratedModules = ["Catalog", "Publication", "Judging", "Organization"];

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

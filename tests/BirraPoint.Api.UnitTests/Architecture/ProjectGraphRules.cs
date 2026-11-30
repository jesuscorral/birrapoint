namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>The allowed shape of the project graph (FR-102, FR-103), as pure functions over assembly names so each rule can be
/// shown to fail on a fake reference set.</summary>
internal static class ProjectGraphRules
{
    public const string Common = "BirraPoint.Common";
    public const string Contracts = "BirraPoint.Contracts";

    private static readonly string[] Hosts = ["BirraPoint.Host"];

    /// <summary>The shared kernel depends on building blocks only: no BirraPoint assembly at all.</summary>
    public static IReadOnlyList<string> CommonOffenders(IEnumerable<string> references) =>
        references.Where(IsBirraPoint).Order(StringComparer.Ordinal).ToList();

    /// <summary>Contracts see the kernel and building blocks, never a module or the host.</summary>
    public static IReadOnlyList<string> ContractsOffenders(IEnumerable<string> references) =>
        references.Where(r => IsBirraPoint(r) && r != Common).Order(StringComparer.Ordinal).ToList();

    /// <summary>A module references no other module and not the host; the compiler enforces it, this guards the project files.
    /// <paramref name="moduleAssemblies"/> is the full module set (assembly names), supplied by the caller so a new module cannot escape.</summary>
    public static IReadOnlyList<string> ModuleOffenders(string module, IEnumerable<string> references, IReadOnlyCollection<string> moduleAssemblies) =>
        references
            .Where(r => r != module && (moduleAssemblies.Contains(r, StringComparer.Ordinal) || Hosts.Contains(r, StringComparer.Ordinal)))
            .Order(StringComparer.Ordinal)
            .ToList();

    private static bool IsBirraPoint(string name) => name.StartsWith("BirraPoint.", StringComparison.Ordinal);
}

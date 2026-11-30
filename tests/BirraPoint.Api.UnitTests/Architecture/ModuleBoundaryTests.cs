using System.Reflection;
using BirraPoint.Common.Domain;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// ADR-0033/ADR-0034 boundary: a module may only reference another module through the shared
/// <c>BirraPoint.Contracts</c> project, and may not touch another module's <c>DbSet</c>s. Source-scan test
/// (single assembly, so reflection cannot see usings).
///
/// Heuristics, deliberately simple:
/// <list type="bullet">
/// <item>Using directives (plain, <c>global</c>, <c>static</c> and alias): any <c>using BirraPoint.Api.Modules.&lt;Y&gt;…;</c>
/// is a violation from module X ≠ Y, with no exemption (<c>BirraPoint.Contracts.*</c> is not a module namespace, so it
/// is always allowed). Fully qualified
/// <c>BirraPoint.Api.Modules.&lt;Y&gt;.…</c> names in code follow the same rule.</item>
/// <item>DbSet access: the DbSet-name → owning-module map is built by reflection over
/// every <c>*DbContext</c> of the API (module = the module segment of the entity's namespace). Only member access on a
/// DbContext-looking receiver (identifier ending in <c>dbContext</c>, <c>db</c>, <c>context</c> or <c>ctx</c>, e.g.
/// <c>_db</c>, <c>appDbContext</c>) is matched, so same-named
/// navigations such as <c>table.Judges</c> are not false positives. <c>Set&lt;T&gt;()</c> and
/// <c>Include</c> navigations are intentionally out of scope.</item>
/// <item>Comments are stripped before matching.</item>
/// <item>Persistence is not exempt (FR-094, FR-099): each module owns one context, so another module's <c>Domain</c>,
/// <c>Persistence</c> or <c>*DbContext</c> is a violation like any other internal namespace, and the kernel
/// (host <c>Common</c>, <c>Composition</c>, <c>Domain</c>, <c>Realtime</c>, plus the <c>BirraPoint.Common</c> and
/// <c>BirraPoint.Contracts</c> projects) may reference no module at all: module contracts live in
/// <c>BirraPoint.Contracts</c>, outside the module namespaces.</item>
/// </list>
///
/// No module-to-module exception and no kernel exception exists: ADR-0033 phase 3 replaced every direct read with a
/// contract, and the shared context that justified the old Persistence/Realtime exemptions is gone.
/// </summary>
public class ModuleBoundaryTests
{
    private const string ModulesNamespace = "BirraPoint.Api.Modules";

    private const string ContractsNamespace = "BirraPoint.Contracts";

    /// <summary>The host assembly (modules still live in it), the shared kernel and the shared contracts: every assembly an
    /// integration event or a notification could be declared in.</summary>
    private static readonly Assembly[] ProductionAssemblies =
        [typeof(BirraPoint.Api.Realtime.CompetitionHub).Assembly, typeof(Entity).Assembly, typeof(BirraPoint.Contracts.Catalog.IStyleCatalog).Assembly];

    private static readonly Assembly Api = typeof(BirraPoint.Api.Realtime.CompetitionHub).Assembly;

    private static readonly string[] KernelFolders = ["Common", "Composition", "Domain", "Realtime"];

    [Fact]
    public void ModulesReferenceOtherModulesOnlyThroughContracts()
    {
        var violations = ScanModules().Select(Describe).ToList();

        Assert.True(violations.Count == 0, "Cross-module references outside Contracts:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void KernelReferencesModulesOnlyThroughContracts()
    {
        var offenders = ScanKernel().Select(Describe).ToList();

        Assert.True(offenders.Count == 0, "Kernel references modules outside Contracts:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// Each module owns its domain errors under <c>Modules/&lt;M&gt;/Errors</c> (ADR-0033/0037), so no
    /// module may depend on the host's cross-cutting error namespace. Cross-module use of another
    /// module's <c>Errors</c> namespace is already rejected by the contracts-only rule above.
    /// </summary>
    [Fact]
    public void ModulesDoNotReferenceTheHostErrorsNamespace()
    {
        const string hostErrors = "BirraPoint.Api.Common.Errors";
        var offenders = HostModuleFolders()
            .SelectMany(dir => SourceFiles($"Modules/{Path.GetFileName(dir)}"))
            .Where(f => f.Source.Contains(hostErrors, StringComparison.Ordinal))
            .Select(f => f.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, $"Modules reference {hostErrors}:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// Modules talk to each other with integration events (FR-081): an event class lives in its publisher's
    /// <c>Contracts.IntegrationEvents</c> namespace, and its stable type name starts with the module name, so the
    /// publisher is clear from the name alone.
    /// </summary>
    [Fact]
    public void IntegrationEventsLiveOnlyInTheirPublishersContractsFolder()
    {
        const string prefix = ContractsNamespace + ".";
        var offenders = ProductionAssemblies.SelectMany(a => a.GetTypes())
            .Select(t => (Type: t, Attribute: t.GetCustomAttribute<BuildingBlocks.Messaging.IntegrationEventAttribute>(inherit: false)))
            .Where(x => x.Attribute is not null)
            .Where(x =>
            {
                var ns = x.Type.Namespace ?? string.Empty;
                if (!ns.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }

                var parts = ns[prefix.Length..].Split('.');
                var module = parts[0];
                var inFolder = parts.Length == 2 && parts[1] == "IntegrationEvents";
                var namedAfterModule = x.Attribute!.Type.StartsWith(module + ".", StringComparison.OrdinalIgnoreCase);
                return !inFolder || !namedAfterModule;
            })
            .Select(x => $"{x.Type.FullName} ({x.Attribute!.Type})")
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(
            offenders.Count == 0,
            "Integration events must be in BirraPoint.Contracts/<M>/IntegrationEvents and named '<module>.<name>':" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// Cross-module effects go through the outbox, not through in-process MediatR notifications published before the
    /// save (FR-081): no module contract exposes an <c>INotification</c>, and the old <c>Contracts/Events</c> folder is
    /// gone.
    /// </summary>
    [Fact]
    public void NoModuleContractExposesAMediatRNotification()
    {
        var notifications = ProductionAssemblies.SelectMany(a => a.GetTypes())
            .Where(t => typeof(MediatR.INotification).IsAssignableFrom(t) && !t.IsInterface)
            .Where(t => (t.Namespace ?? string.Empty).StartsWith(ContractsNamespace, StringComparison.Ordinal))
            .Select(t => t.FullName!)
            .Order(StringComparer.Ordinal)
            .ToList();
        var legacyFolders = Directory.GetDirectories(ContractsRoot)
            .Select(dir => Path.Combine(dir, "Events"))
            .Where(Directory.Exists)
            .Select(dir => Path.GetRelativePath(ContractsRoot, dir).Replace('\\', '/'))
            .ToList();

        Assert.True(notifications.Count == 0, "Module contracts expose MediatR notifications:" + Environment.NewLine + string.Join(Environment.NewLine, notifications));
        Assert.True(legacyFolders.Count == 0, "Contracts/<M>/Events folders must not exist:" + Environment.NewLine + string.Join(Environment.NewLine, legacyFolders));
    }

    private static string Describe(Violation v) => $"{v.File} -> {v.Module}: {string.Join("; ", v.Members.Order(StringComparer.Ordinal))}";

    private static string ApiRoot { get; } = FindApiRoot();

    private static string FindApiRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BirraPoint.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "BirraPoint.Api");
    }

    private static string ContractsRoot { get; } = Path.Combine(Path.GetDirectoryName(ApiRoot)!, "BirraPoint.Contracts");

    private static string CommonRoot { get; } = Path.Combine(Path.GetDirectoryName(ApiRoot)!, "BirraPoint.Common");

    /// <summary>DbSet property name → module owning its entity (by namespace segment after Modules), over every
    /// <c>DbContext</c> declared in the API assembly.</summary>
    private static Dictionary<string, string> DbSetOwners()
    {
        var api = Api;
        const string prefix = ModulesNamespace + ".";
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var dbContext in api.GetTypes().Where(t => typeof(Microsoft.EntityFrameworkCore.DbContext).IsAssignableFrom(t)))
        {
            foreach (var property in dbContext.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!property.PropertyType.IsGenericType
                    || !property.PropertyType.GetGenericTypeDefinition().Name.StartsWith("DbSet", StringComparison.Ordinal))
                {
                    continue;
                }

                var ns = property.PropertyType.GetGenericArguments()[0].Namespace;
                if (ns is not null && ns.StartsWith(prefix, StringComparison.Ordinal))
                {
                    map[property.Name] = ns[prefix.Length..].Split('.')[0];
                }
            }
        }

        return map;
    }

    /// <summary>Sources of the shared kernel and shared contracts projects, which sit beside the host project.</summary>
    private static IEnumerable<(string Relative, string Source)> SourceFilesAt(string root) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(path => (Relative: Path.GetRelativePath(Path.GetDirectoryName(ApiRoot)!, path).Replace(Path.DirectorySeparatorChar, '/'), path))
            .Where(f => !f.Relative.Contains("/obj/", StringComparison.Ordinal) && !f.Relative.Contains("/bin/", StringComparison.Ordinal))
            .Select(f => (f.Relative, File.ReadAllText(f.path)));

    private static IEnumerable<(string Relative, string Source)> SourceFiles(string folder) =>
        Directory.EnumerateFiles(Path.Combine(ApiRoot, folder), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Relative: Path.GetRelativePath(ApiRoot, path).Replace('\\', '/'), path))
            .Where(f => !f.Relative.Contains("/obj/", StringComparison.Ordinal) && !f.Relative.Contains("/bin/", StringComparison.Ordinal))
            .Select(f => (f.Relative, File.ReadAllText(f.path)));

    /// <summary>Modules still living in the host (none once every module is its own project).</summary>
    private static string[] HostModuleFolders() =>
        Directory.Exists(Path.Combine(ApiRoot, "Modules")) ? Directory.GetDirectories(Path.Combine(ApiRoot, "Modules")) : [];

    private static List<Violation> ScanModules()
    {
        var dbSets = DbSetOwners();
        var violations = new List<Violation>();

        foreach (var moduleDir in HostModuleFolders())
        {
            var module = Path.GetFileName(moduleDir);
            foreach (var (relative, source) in SourceFiles($"Modules/{module}"))
            {
                violations.AddRange(ModuleBoundaryScanner.Scan(relative, source, module, dbSets));
            }
        }

        return Distinct(violations);
    }

    private static List<Violation> ScanKernel()
    {
        var dbSets = DbSetOwners();
        var violations = KernelFolders
            .Where(folder => Directory.Exists(Path.Combine(ApiRoot, folder)))
            .SelectMany(SourceFiles)
            .Concat(SourceFilesAt(CommonRoot))
            .Concat(SourceFilesAt(ContractsRoot))
            .SelectMany(f => ModuleBoundaryScanner.Scan(f.Relative, f.Source, ownModule: null, dbSets))
            .ToList();

        return Distinct(violations);
    }

    private static List<Violation> Distinct(List<Violation> violations) =>
        violations
            .GroupBy(v => (v.File, v.Module))
            .Select(g => new Violation(g.Key.File, g.Key.Module, g.SelectMany(v => v.Members).ToHashSet(StringComparer.Ordinal)))
            .OrderBy(v => v.File, StringComparer.Ordinal)
            .ToList();
}

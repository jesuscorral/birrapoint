using System.Reflection;
using BirraPoint.Common.Domain;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// ADR-0033/ADR-0034 boundary, over every module project under <c>src/Modules</c>: a module may only reference another
/// module through the shared <c>BirraPoint.Contracts</c> project, and may not touch another module's <c>DbSet</c>s.
/// Source-scan test (reflection cannot see usings); the scanner is exercised on snippets and throw-away folders in
/// <see cref="ModuleBoundaryScannerTests"/>.
///
/// Heuristics, deliberately simple:
/// <list type="bullet">
/// <item>Using directives (plain, <c>global</c>, <c>static</c> and alias): any <c>using BirraPoint.&lt;Y&gt;…;</c>
/// is a violation from module X ≠ Y, with no exemption (<c>BirraPoint.Contracts.*</c> is not a module namespace, so it
/// is always allowed). Fully qualified <c>BirraPoint.&lt;Y&gt;.…</c> names in code follow the same rule.</item>
/// <item>DbSet access: the DbSet-name → owning-module map is built by reflection over
/// every <c>*DbContext</c> of the module assemblies (module = the module segment of the entity's namespace). Only member
/// access on a DbContext-looking receiver (identifier ending in <c>dbContext</c>, <c>db</c>, <c>context</c> or <c>ctx</c>,
/// e.g. <c>_db</c>, <c>appDbContext</c>) is matched, so same-named navigations such as <c>table.Judges</c> are not false
/// positives. <c>Set&lt;T&gt;()</c> and <c>Include</c> navigations are intentionally out of scope.</item>
/// <item>Comments are stripped before matching.</item>
/// <item>Persistence is not exempt (FR-094, FR-099): each module owns one context, so another module's <c>Domain</c>,
/// <c>Persistence</c> or <c>*DbContext</c> is a violation like any other internal namespace, and the kernel (the
/// <c>BirraPoint.Common</c> and <c>BirraPoint.Contracts</c> projects, plus the host's <c>Common</c>, <c>Composition</c>,
/// <c>Domain</c> and <c>Realtime</c> folders) may reference no module at all: module contracts live in
/// <c>BirraPoint.Contracts</c>, outside the module namespaces.</item>
/// </list>
///
/// No module-to-module exception and no kernel exception exists.
/// </summary>
public class ModuleBoundaryTests
{
    private const string ContractsNamespace = "BirraPoint.Contracts";

    private static Assembly[] ModuleAssemblies { get; } = ArchitectureScope.Modules.Select(m => Assembly.Load($"BirraPoint.{m}")).ToArray();

    /// <summary>Every module assembly, the host, the shared kernel and the shared contracts: every assembly an
    /// integration event or a notification could be declared in.</summary>
    private static readonly Assembly[] ProductionAssemblies =
    [
        typeof(Program).Assembly,
        typeof(Entity).Assembly,
        typeof(BirraPoint.Contracts.Catalog.IStyleCatalog).Assembly,
        .. ModuleAssemblies,
    ];

    [Fact]
    public void EveryModuleIsScanned()
    {
        Assert.NotEmpty(ModuleAssemblies);
        Assert.Equal(ArchitectureScope.Modules.Select(m => $"BirraPoint.{m}"), ModuleAssemblies.Select(a => a.GetName().Name));
    }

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
    /// Each module owns its domain errors under its project's <c>Errors</c> folder (ADR-0033/0037), so no
    /// module may depend on the host's cross-cutting error namespace. Cross-module use of another
    /// module's <c>Errors</c> namespace is already rejected by the contracts-only rule above.
    /// </summary>
    [Fact]
    public void ModulesDoNotReferenceTheHostErrorsNamespace()
    {
        var hostErrors = $"{ArchitectureScope.HostName}.Common.Errors";
        var offenders = ArchitectureScope.Modules
            .SelectMany(module => ModuleBoundaryScanner.FilesReferencing(ArchitectureScope.ModuleFolder(module), hostErrors))
            .ToList();

        Assert.True(offenders.Count == 0, $"Modules reference {hostErrors}:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// Modules talk to each other with integration events (FR-081): an event class lives in its publisher's
    /// <c>Contracts.IntegrationEvents</c> namespace, and its stable type name starts with the module name, so the
    /// publisher is clear from the name alone. A module's background messages (<c>&lt;Area&gt;/Jobs/</c>) carry a stable name
    /// too but never leave the module (ADR-0047), so they are not integration events.
    /// </summary>
    [Fact]
    public void IntegrationEventsLiveOnlyInTheirPublishersContractsFolder()
    {
        const string prefix = ContractsNamespace + ".";
        var offenders = ProductionAssemblies.SelectMany(a => a.GetTypes())
            .Select(t => (Type: t, Name: EventEntityName(t)))
            .Where(x => x.Name is not null)
            .Where(x =>
            {
                var ns = x.Type.Namespace ?? string.Empty;
                if (IsModuleBackgroundMessage(x.Type))
                {
                    return false;
                }

                if (!ns.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }

                var parts = ns[prefix.Length..].Split('.');
                var module = parts[0];
                var inFolder = parts.Length == 2 && parts[1] == "IntegrationEvents";
                var namedAfterModule = x.Name!.StartsWith(module + ".", StringComparison.OrdinalIgnoreCase);
                return !inFolder || !namedAfterModule;
            })
            .Select(x => $"{x.Type.FullName} ({x.Name})")
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(
            offenders.Count == 0,
            "Integration events must be in BirraPoint.Contracts/<M>/IntegrationEvents and named '<module>.<name>':" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    private static bool IsModuleBackgroundMessage(Type type) =>
        !type.IsPublic
        && (type.Assembly.GetName().Name ?? string.Empty).StartsWith("BirraPoint.", StringComparison.Ordinal)
        && (type.Namespace ?? string.Empty).Split('.').Contains("Jobs", StringComparer.Ordinal);

    /// <summary>The message entity name a contract type declares with <c>EntityName</c> (the stable name of the event on
    /// the bus), or null for a type that is not an integration event. Read by attribute name so the test project does
    /// not reference the bus library.</summary>
    private static string? EventEntityName(Type type) =>
        type.GetCustomAttributes(inherit: false)
            .Where(a => a.GetType().Name == "EntityNameAttribute")
            .Select(a => a.GetType().GetProperty("EntityName")?.GetValue(a) as string)
            .FirstOrDefault();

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

    private static string SrcRoot { get; } = Path.Combine(ArchitectureScope.RepositoryRoot, "src");

    private static string ContractsRoot { get; } = Path.Combine(SrcRoot, "BirraPoint.Contracts");

    private static string CommonRoot { get; } = Path.Combine(SrcRoot, "BirraPoint.Common");

    /// <summary>DbSet property name → module owning its entity (by the module segment of the entity's namespace), over every
    /// <c>DbContext</c> declared in a module assembly.</summary>
    private static Dictionary<string, string> DbSetOwners()
    {
        const string prefix = "BirraPoint.";
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var dbContext in ModuleAssemblies.SelectMany(a => a.GetTypes()).Where(t => typeof(Microsoft.EntityFrameworkCore.DbContext).IsAssignableFrom(t)))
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

    private static List<Violation> ScanModules()
    {
        var dbSets = DbSetOwners();
        Assert.NotEmpty(dbSets);

        return Distinct(ArchitectureScope.Modules
            .SelectMany(module => ModuleBoundaryScanner.ScanModuleFolder(module, ArchitectureScope.ModuleFolder(module), dbSets))
            .ToList());
    }

    private static List<Violation> ScanKernel()
    {
        var dbSets = DbSetOwners();
        string[] hostKernelFolders = ["Common", "Composition", "Domain", "Realtime"];
        var folders = hostKernelFolders
            .Select(folder => Path.Combine(ArchitectureScope.HostFolder, folder))
            .Where(Directory.Exists)
            .Append(CommonRoot)
            .Append(ContractsRoot);

        return Distinct(folders.SelectMany(folder => ModuleBoundaryScanner.ScanKernelFolder(folder, dbSets)).ToList());
    }

    private static List<Violation> Distinct(List<Violation> violations) =>
        violations
            .GroupBy(v => (v.File, v.Module))
            .Select(g => new Violation(g.Key.File, g.Key.Module, g.SelectMany(v => v.Members).ToHashSet(StringComparer.Ordinal)))
            .OrderBy(v => v.File, StringComparer.Ordinal)
            .ToList();
}

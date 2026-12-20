using System.Reflection;
using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Catalog;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>FR-102/FR-103: Common and Contracts are leaves of the graph; every module references neither another module nor the host.</summary>
public class ProjectGraphTests
{
    private static IEnumerable<string> ReferencesOf(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!);

    [Fact]
    public void CommonReferencesNoBirraPointAssembly() =>
        Assert.Empty(ProjectGraphRules.CommonOffenders(ReferencesOf(typeof(Entity).Assembly)));

    [Fact]
    public void ContractsReferenceOnlyCommonAndBuildingBlocks() =>
        Assert.Empty(ProjectGraphRules.ContractsOffenders(ReferencesOf(typeof(IStyleCatalog).Assembly)));

    [Fact]
    public void AssembliesAreNamedAsTheProjectGraphExpects()
    {
        Assert.Equal(ProjectGraphRules.Common, typeof(Entity).Assembly.GetName().Name);
        Assert.Equal(ProjectGraphRules.Contracts, typeof(IStyleCatalog).Assembly.GetName().Name);
    }

    [Fact]
    public void NoProjectReferencesTheRemovedJobsBlock()
    {
        var assemblies = new[] { typeof(Entity).Assembly, typeof(IStyleCatalog).Assembly }
            .Concat(ArchitectureScope.Modules.Select(m => Assembly.Load($"BirraPoint.{m}")));

        var offenders = assemblies
            .SelectMany(a => ReferencesOf(a).Where(r => r.StartsWith("BuildingBlocks.Jobs", StringComparison.Ordinal)).Select(r => $"{a.GetName().Name} -> {r}"))
            .ToList();

        Assert.Empty(offenders);
    }

    private static readonly string[] ModuleSet = ["BirraPoint.Judging", "BirraPoint.Organization"];

    private static string[] ModuleAssemblyNames { get; } = ArchitectureScope.Modules.Select(m => $"BirraPoint.{m}").ToArray();

    [Fact]
    public void EveryModuleReferencesNoOtherModuleAndNotTheHost()
    {
        var offenders = ArchitectureScope.Modules
            .SelectMany(module =>
            {
                var name = $"BirraPoint.{module}";
                return ProjectGraphRules.ModuleOffenders(name, ReferencesOf(Assembly.Load(name)), ModuleAssemblyNames).Select(r => $"{name} -> {r}");
            })
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void CommonRuleReportsAnyBirraPointReference() =>
        Assert.Equal(["BirraPoint.Catalog"], ProjectGraphRules.CommonOffenders(["BuildingBlocks.Audit", "BirraPoint.Catalog", "System.Runtime"]));

    [Fact]
    public void ContractsRuleAllowsCommonButReportsModulesAndHost() =>
        Assert.Equal(
            ["BirraPoint.Host", "BirraPoint.Judging"],
            ProjectGraphRules.ContractsOffenders(["BirraPoint.Common", "BuildingBlocks.Audit", "BirraPoint.Judging", "BirraPoint.Host"]));

    [Fact]
    public void ModuleRuleReportsAnotherModuleAndTheHostButNotItself() =>
        Assert.Equal(
            ["BirraPoint.Host", "BirraPoint.Organization"],
            ProjectGraphRules.ModuleOffenders(
                "BirraPoint.Judging",
                ["BirraPoint.Judging", "BirraPoint.Common", "BirraPoint.Contracts", "BirraPoint.Organization", "BirraPoint.Host"],
                ModuleSet));

    [Fact]
    public void ModuleRuleReportsAModuleOutsideTheFixedFourWhenItIsInTheSuppliedSet() =>
        Assert.Equal(
            ["BirraPoint.Fifth"],
            ProjectGraphRules.ModuleOffenders("BirraPoint.Judging", ["BirraPoint.Fifth"], [.. ModuleSet, "BirraPoint.Fifth"]));

    [Fact]
    public void ModuleRuleOnlyKnowsTheSuppliedModules() =>
        Assert.Empty(ProjectGraphRules.ModuleOffenders("BirraPoint.Judging", ["BirraPoint.Fifth"], ModuleSet));

    [Fact]
    public void ModuleRuleSetCoversEveryDiscoveredModule()
    {
        Assert.NotEmpty(ModuleAssemblyNames);
        var first = ModuleAssemblyNames[0];
        Assert.Equal(
            ModuleAssemblyNames.Skip(1).Order(StringComparer.Ordinal),
            ProjectGraphRules.ModuleOffenders(first, ModuleAssemblyNames, ModuleAssemblyNames));
    }

    [Fact]
    public void ModuleRuleAcceptsCommonContractsAndBuildingBlocks() =>
        Assert.Empty(ProjectGraphRules.ModuleOffenders("BirraPoint.Judging", ["BirraPoint.Common", "BirraPoint.Contracts", "BuildingBlocks.Audit"], ModuleSet));
}

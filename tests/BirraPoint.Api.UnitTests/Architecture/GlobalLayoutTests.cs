namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>FR-109: the host holds no module code and no project of the source tree uses a retired layout name.</summary>
public sealed class GlobalLayoutTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "birrapoint-global-" + Guid.NewGuid().ToString("N"));

    public GlobalLayoutTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Src { get; } = Path.Combine(ArchitectureScope.RepositoryRoot, "src");

    [Fact]
    public void HostContainsNoModulesNamespace()
    {
        var offenders = typeof(Program).Assembly.GetTypes()
            .Where(t => t.Namespace is not null && t.Namespace.Split('.').Contains("Modules"))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void HostHoldsNoModulesFolder() =>
        Assert.Empty(GlobalLayoutRules.HostsWithAModulesFolder(Src, ["BirraPoint.Api", "BirraPoint.Host", ArchitectureScope.HostName]));

    [Fact]
    public void NoSourceFileUsesARetiredLayoutName() =>
        Assert.Empty(GlobalLayoutRules.RetiredLayoutOffenders(GlobalLayoutRules.ProductionFiles(Src)));

    [Fact]
    public void EveryModuleIsAProjectFolderWithACsproj()
    {
        var missing = ArchitectureScope.Modules
            .Where(module => !File.Exists(Path.Combine(ArchitectureScope.ModuleFolder(module), $"BirraPoint.{module}.csproj")))
            .ToList();

        Assert.NotEmpty(ArchitectureScope.Modules);
        Assert.Empty(missing);
    }

    [Fact]
    public void AModulesFolderInsideAProjectIsReported()
    {
        Directory.CreateDirectory(Path.Combine(_root, "BirraPoint.Host", "Modules", "Judging"));
        Directory.CreateDirectory(Path.Combine(_root, "BirraPoint.Common", "Persistence"));

        Assert.Equal(["BirraPoint.Host"], GlobalLayoutRules.HostsWithAModulesFolder(_root, ["BirraPoint.Host", "BirraPoint.Common"]));
    }

    [Theory]
    [InlineData("Modules/BirraPoint.Judging/Features/Tables/Features/Create/Handler.cs")]
    [InlineData("BirraPoint.Host/Tables/CommonComponents/Helper.cs")]
    [InlineData("Modules/BirraPoint.Judging/Tables/BaseTablesEndpoints.cs")]
    [InlineData("Modules/BirraPoint.Judging/JudgingModuleEndpoints.cs")]
    public void RetiredLayoutNamesAreReported(string path) =>
        Assert.Equal([path], GlobalLayoutRules.RetiredLayoutOffenders([path, "Modules/BirraPoint.Judging/Tables/Create/Handler.cs"]));

    [Fact]
    public void BuildOutputAndThePwaAreNotScanned()
    {
        foreach (var file in new[] { "BirraPoint.Host/obj/Debug/CommonComponents/X.cs", "Birrapoint.Web/src/app/Features/a/Features/b.ts", "BirraPoint.Host/Program.cs" })
        {
            var path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "// fixture");
        }

        Assert.Equal(["BirraPoint.Host/Program.cs"], GlobalLayoutRules.ProductionFiles(_root).ToList());
    }
}

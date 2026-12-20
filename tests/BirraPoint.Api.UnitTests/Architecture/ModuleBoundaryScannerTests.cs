namespace BirraPoint.Api.UnitTests.Architecture;

public sealed class ModuleBoundaryScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "birrapoint-boundary-" + Guid.NewGuid().ToString("N"));

    public ModuleBoundaryScannerTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Fixture(string module, string file, string source)
    {
        var folder = Path.Combine(_root, $"BirraPoint.{module}");
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
        return folder;
    }

    private static readonly Dictionary<string, string> DbSets = new(StringComparer.Ordinal)
    {
        ["BeerEntries"] = "Organization",
        ["Judges"] = "Organization",
        ["Evaluations"] = "Judging",
    };

    private static List<Violation> Scan(string source, string? ownModule = "Judging") =>
        ModuleBoundaryScanner.Scan("Modules/Judging/X.cs", source, ownModule, DbSets).ToList();

    [Fact]
    public void PlainUsingOfForeignModuleIsFlagged()
    {
        var violation = Assert.Single(Scan("using BirraPoint.Organization.Domain;"));

        Assert.Equal("Organization", violation.Module);
        Assert.Contains("using:Domain", violation.Members);
    }

    [Theory]
    [InlineData("using static BirraPoint.Organization.Domain.Rules;")]
    [InlineData("global using BirraPoint.Organization.Domain;")]
    [InlineData("using Org = BirraPoint.Organization.Domain;")]
    [InlineData("using Competition = BirraPoint.Organization.Domain.Competition;")]
    public void UsingVariantsOfForeignModuleAreFlagged(string source)
    {
        var violation = Assert.Single(Scan(source));

        Assert.Equal("Organization", violation.Module);
    }

    [Fact]
    public void ForeignModuleContractsNamespaceUsingAndAliasAreFlagged()
    {
        Assert.Single(Scan("using BirraPoint.Organization.Contracts;"));
        Assert.Single(Scan("using Dtos = BirraPoint.Organization.Contracts.Dtos;"));
    }

    [Fact]
    public void SharedContractsProjectNamespaceIsAllowed()
    {
        Assert.Empty(Scan("using BirraPoint.Contracts.Organization;"));
        Assert.Empty(Scan("BirraPoint.Contracts.Organization.IJudgeDirectory d;"));
    }

    [Fact]
    public void OwnModuleUsingIsAllowed() =>
        Assert.Empty(Scan("using BirraPoint.Judging.Domain;"));

    [Fact]
    public void FullyQualifiedForeignNameInCodeIsFlagged()
    {
        var violation = Assert.Single(Scan("var x = new BirraPoint.Organization.Domain.BeerEntry();"));

        Assert.Equal("Organization", violation.Module);
        Assert.Contains("fqn:Domain.BeerEntry", violation.Members);
    }

    [Fact]
    public void FullyQualifiedGlobalForeignNameIsFlagged() =>
        Assert.Single(Scan("global::BirraPoint.Organization.Domain.BeerEntry e;"));

    [Fact]
    public void FullyQualifiedForeignModuleContractsNameIsFlagged() =>
        Assert.Single(Scan("BirraPoint.Organization.Contracts.IJudgeDirectory d;"));

    [Fact]
    public void FullyQualifiedNameInCommentIsIgnored() =>
        Assert.Empty(Scan("// see BirraPoint.Organization.Domain.BeerEntry\n/* BirraPoint.Organization.Domain.X */"));

    [Fact]
    public void NamespaceDeclarationIsNotAReference() =>
        Assert.Empty(Scan("namespace BirraPoint.Organization.Domain;"));

    [Theory]
    [InlineData("ctx.BeerEntries")]
    [InlineData("_db.BeerEntries")]
    [InlineData("appDbContext.BeerEntries")]
    [InlineData("this.dbContext.BeerEntries")]
    [InlineData("dbContext.BeerEntries")]
    [InlineData("_context.BeerEntries")]
    public void DbSetOfForeignModuleOnContextReceiverIsFlagged(string access)
    {
        var violation = Assert.Single(Scan($"var q = {access}.Where(e => true);"));

        Assert.Equal("Organization", violation.Module);
        Assert.Contains("BeerEntries", violation.Members);
    }

    [Fact]
    public void DbSetOfOwnModuleIsAllowed() =>
        Assert.Empty(Scan("var q = ctx.Evaluations;"));

    [Theory]
    [InlineData("table.Judges")]
    [InlineData("entry.BeerEntries")]
    [InlineData("competition.Judges.Count")]
    public void NavigationsWithSameNameAreNotFlagged(string access) =>
        Assert.Empty(Scan($"var n = {access};"));

    [Fact]
    public void ForeignModuleDbContextTypeIsFlagged()
    {
        var violation = Assert.Single(Scan("private readonly OrganizationDbContext _db;"));

        Assert.Equal("Organization", violation.Module);
        Assert.Contains("dbcontext:OrganizationDbContext", violation.Members);
    }

    [Fact]
    public void OwnModuleDbContextTypeIsAllowed() =>
        Assert.Empty(Scan("private readonly JudgingDbContext _db;"));

    [Fact]
    public void BuildingBlockContextsAreAllowedFromAnyModule() =>
        Assert.Empty(Scan("private readonly MessagingDbContext _messaging; private readonly AuditDbContext _audit;"));

    [Fact]
    public void KernelMayNotUseAnyModuleDbContext() =>
        Assert.Single(ModuleBoundaryScanner.Scan("Realtime/X.cs", "JudgingDbContext db;", ownModule: null, DbSets));

    [Fact]
    public void ModuleDbContextNameInCommentIsIgnored() =>
        Assert.Empty(Scan("// reads OrganizationDbContext" + Environment.NewLine + "/* CatalogDbContext */"));

    [Fact]
    public void RecognisedModulesAreTheModulesUnderSrcModules() =>
        Assert.Equal(ArchitectureScope.Modules, ModuleBoundaryScanner.KnownModules.Order(StringComparer.Ordinal));

    [Fact]
    public void ModuleFolderReferencingAnotherModuleIsReported()
    {
        var folder = Fixture("Judging", "Tables/Handler.cs", "using BirraPoint.Organization.Domain;\nclass X { }");

        var violation = Assert.Single(ModuleBoundaryScanner.ScanModuleFolder("Judging", folder, DbSets));

        Assert.Equal("Organization", violation.Module);
        Assert.Equal("Judging/Tables/Handler.cs", violation.File);
    }

    [Fact]
    public void ModuleFolderUsingOnlyItselfAndContractsIsClean()
    {
        var folder = Fixture("Judging", "Tables/Handler.cs", "using BirraPoint.Judging.Domain;\nusing BirraPoint.Contracts.Organization;\nclass X { }");

        Assert.Empty(ModuleBoundaryScanner.ScanModuleFolder("Judging", folder, DbSets));
    }

    [Fact]
    public void KernelFolderReferencingAModuleIsReported()
    {
        var folder = Fixture("Common", "Realtime/Hub.cs", "using BirraPoint.Judging.Domain;\nclass X { }");

        Assert.Single(ModuleBoundaryScanner.ScanKernelFolder(folder, DbSets));
    }

    [Fact]
    public void ModuleFolderReferencingTheHostErrorsNamespaceIsReported()
    {
        var folder = Fixture("Judging", "Errors/E.cs", "using BirraPoint.Host.Common.Errors;\nclass X { }");

        Assert.Equal(["BirraPoint.Judging/Errors/E.cs"], ModuleBoundaryScanner.FilesReferencing(folder, "BirraPoint.Host.Common.Errors"));
    }

    [Fact]
    public void HostErrorsNamespaceInACommentIsNotAReference()
    {
        var folder = Fixture("Judging", "Errors/E.cs", "// BirraPoint.Host.Common.Errors\nclass X { }");

        Assert.Empty(ModuleBoundaryScanner.FilesReferencing(folder, "BirraPoint.Host.Common.Errors"));
    }
}

using System.Reflection;
using System.Text.RegularExpressions;
using BirraPoint.Contracts.Organization.IntegrationEvents;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// Messaging boundaries of ADR-0045 (FR-123, FR-132): the contracts carry only the message attributes of
/// <c>MassTransit.Abstractions</c>; a module reaches the bus only through <c>IOutboxPublisher</c> (a publish through
/// the root bus bypasses the outbox, R-108-2); the <c>messaging</c> schema belongs to the shared context in
/// <c>BirraPoint.Common</c>, never to a module.
/// </summary>
public sealed partial class MessagingArchitectureTests
{
    private static readonly Assembly ContractsAssembly = typeof(CompetitionFinalized).Assembly;

    private static readonly string[] CoreAssemblies = ["BirraPoint.Host", "BirraPoint.Common", "BirraPoint.Contracts"];

    private static readonly string[] AllowedContractAttributes = ["EntityNameAttribute", "MessageUrnAttribute"];

    [Fact]
    public void ContractsReferenceMassTransitAbstractionsOnly()
    {
        var referenced = ContractsAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n.StartsWith("MassTransit", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(["MassTransit.Abstractions"], referenced);
    }

    [Fact]
    public void ContractsUseNoMassTransitTypeExceptTheMessageAttributes()
    {
        var offenders = MassTransitTypeUses(ContractsAssembly).Except(AllowedContractAttributes).Order(StringComparer.Ordinal).ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void EveryIntegrationEventHasAStableNameAndUrn()
    {
        var events = ContractsAssembly.GetTypes()
            .Where(t => t.Namespace?.EndsWith(".IntegrationEvents", StringComparison.Ordinal) == true && t.IsClass)
            .ToList();

        Assert.NotEmpty(events);
        var missing = events
            .Where(t => !t.GetCustomAttributes().Any(a => a.GetType().Name == "EntityNameAttribute")
                     || !t.GetCustomAttributes().Any(a => a.GetType().Name == "MessageUrnAttribute"))
            .Select(t => t.Name)
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void ModulesNeverUseTheRootBusOrAPublishEndpoint()
    {
        var offenders = ModuleSources()
            .Where(f => RootBus().IsMatch(ModuleBoundaryScanner.StripComments(f.Source)))
            .Select(f => f.Relative)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoModuleMapsTheMessagingTables()
    {
        var offenders = ModuleSources()
            .Where(f => MessagingMapping().IsMatch(ModuleBoundaryScanner.StripComments(f.Source)))
            .Select(f => f.Relative)
            .ToList();

        Assert.Empty(offenders);
    }

    // FR-128, SC-043: the legacy outbox/inbox block is gone; no BirraPoint assembly or project may depend on it.
    [Fact]
    public void NoBirraPointAssemblyReferencesTheLegacyMessagingBlock()
    {
        var names = CoreAssemblies
            .Concat(ArchitectureScope.Modules.Select(m => $"BirraPoint.{m}"));

        var offenders = names
            .Where(name => Assembly.Load(name).GetReferencedAssemblies()
                .Any(a => string.Equals(a.Name, "BuildingBlocks.Messaging", StringComparison.Ordinal)))
            .ToList();

        Assert.Empty(offenders);
    }

    // FR-128, SC-043
    [Fact]
    public void NoSourceProjectReferencesTheLegacyMessagingBlock()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(ArchitectureScope.RepositoryRoot, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).Equals("BuildingBlocks.Messaging.csproj", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("BuildingBlocks.Messaging.csproj", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(ArchitectureScope.RepositoryRoot, f))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("public sealed class H(IBus bus) { }", true)]
    [InlineData("private readonly IBusControl _bus;", true)]
    [InlineData("public sealed class H(IPublishEndpoint publish) { }", true)]
    [InlineData("public sealed class H(IOutboxPublisher publisher) { }", false)]
    [InlineData("// IBus is forbidden here", false)]
    [InlineData("public sealed class C : IConsumer<CompetitionFinalized> { }", false)]
    public void RootBusRuleMatchesTheForbiddenTypesOnly(string source, bool expected) =>
        Assert.Equal(expected, RootBus().IsMatch(ModuleBoundaryScanner.StripComments(source)));

    [Theory]
    [InlineData("modelBuilder.AddOutboxStateEntity();", true)]
    [InlineData("modelBuilder.AddInboxStateEntity();", true)]
    [InlineData("modelBuilder.AddOutboxMessageEntity();", true)]
    [InlineData("modelBuilder.HasDefaultSchema(\"messaging\");", true)]
    [InlineData("var schema = \"judging\";", false)]
    public void MessagingMappingRuleMatchesTheSharedContextsMapping(string source, bool expected) =>
        Assert.Equal(expected, MessagingMapping().IsMatch(ModuleBoundaryScanner.StripComments(source)));

    private static IEnumerable<(string Relative, string Source)> ModuleSources() =>
        ArchitectureScope.Modules.SelectMany(module =>
            ArchitectureScope.SourceFiles(ArchitectureScope.ModuleFolder(module)).Select(f => ($"{module}/{f.Relative}", f.Source)));

    /// <summary>Names of the types of namespace <c>MassTransit</c> an assembly's types use in their shape: base type,
    /// interfaces, members, parameters and attributes.</summary>
    private static IEnumerable<string> MassTransitTypeUses(Assembly assembly)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var uses = new List<Type>();
        foreach (var type in assembly.GetTypes())
        {
            uses.Add(type.BaseType ?? typeof(object));
            uses.AddRange(type.GetInterfaces());
            uses.AddRange(type.GetCustomAttributes(inherit: false).Select(a => a.GetType()));
            uses.AddRange(type.GetFields(all).Select(f => f.FieldType));
            uses.AddRange(type.GetProperties(all).Select(p => p.PropertyType));
            uses.AddRange(type.GetMethods(all).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)));
            uses.AddRange(type.GetConstructors(all).SelectMany(c => c.GetParameters().Select(p => p.ParameterType)));
        }

        return uses
            .SelectMany(Flatten)
            .Where(t => t.Namespace is { } ns && (ns == "MassTransit" || ns.StartsWith("MassTransit.", StringComparison.Ordinal)))
            .Select(t => t.Name)
            .Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<Type> Flatten(Type type)
    {
        yield return type;
        if (type.HasElementType && type.GetElementType() is { } element)
        {
            foreach (var inner in Flatten(element))
            {
                yield return inner;
            }
        }

        if (type.IsGenericType)
        {
            foreach (var inner in type.GetGenericArguments().SelectMany(Flatten))
            {
                yield return inner;
            }
        }
    }

    [GeneratedRegex(@"\b(IBus|IBusControl|IPublishEndpoint)\b", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 5000)]
    private static partial Regex RootBus();

    [GeneratedRegex(@"\bAdd(Inbox|Outbox)(State|Message)Entity\b|""messaging""", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 5000)]
    private static partial Regex MessagingMapping();
}

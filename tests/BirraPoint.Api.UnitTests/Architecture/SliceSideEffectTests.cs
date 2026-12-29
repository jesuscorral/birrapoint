using System.Reflection;
using System.Runtime.CompilerServices;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// A slice decides and persists; its side effects (realtime pushes, integration events) belong to the domain-event
/// handlers that run in the same unit of work (FR-131, SC-044). Neither a slice <c>Handler</c> nor any helper of a slice
/// area may take <see cref="IEventPublisher"/> or <see cref="IOutboxPublisher"/>; only the domain-event handlers
/// (<c>*.DomainEvents</c>), the reactions to integration events (<c>*.Integration</c>) and the background consumers
/// (<c>*.Jobs</c>, which are not slices: they publish the next step of the work they run, ADR-0047) may.
/// </summary>
public sealed class SliceSideEffectTests
{
    private static readonly Type[] SideEffectServices = [typeof(IEventPublisher), typeof(IOutboxPublisher)];

    private static readonly string[] ModuleAssemblyNames =
        ["BirraPoint.Catalog", "BirraPoint.Organization", "BirraPoint.Judging", "BirraPoint.Publication"];

    private const BindingFlags AllMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void NoSliceCodeDependsOnAPublisher()
    {
        var offenders = Offenders(ModuleAssemblyNames.Select(Assembly.Load).SelectMany(a => a.GetTypes()).Select(t => (t, t.Namespace)));

        Assert.True(offenders.Count == 0, $"Slice code publishes side effects directly (FR-131):{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");
    }

#pragma warning disable CA1812 // Only its constructor parameters are inspected, through reflection.
    private sealed class PublishingType(IOutboxPublisher publisher)
    {
        public IOutboxPublisher Publisher { get; } = publisher;
    }
#pragma warning restore CA1812

    [Theory]
    [InlineData("BirraPoint.Organization.JudgeApplications.Jobs")]
    [InlineData("BirraPoint.Publication.Dispatch.Jobs")]
    [InlineData("BirraPoint.Organization.JudgeApplications.DomainEvents")]
    [InlineData("BirraPoint.Organization.Integration")]
    public void BackgroundConsumerDomainEventAndIntegrationNamespacesMayTakeAPublisher(string ns) =>
        Assert.Empty(Offenders([(typeof(PublishingType), ns)]));

    [Theory]
    [InlineData("BirraPoint.Organization.JudgeApplications.Decide")]
    [InlineData("BirraPoint.Organization.JudgeApplications.Shared")]
    [InlineData("BirraPoint.Organization.JudgeApplications")]
    public void ASliceOrItsHelpersMayStillNotTakeAPublisher(string ns) =>
        Assert.Equal([$"{typeof(PublishingType).FullName} -> {nameof(IOutboxPublisher)}"], Offenders([(typeof(PublishingType), ns)]));

    private static List<string> Offenders(IEnumerable<(Type Type, string? Namespace)> types) =>
        [.. types
            .Where(t => !t.Type.IsDefined(typeof(CompilerGeneratedAttribute)) && !IsAllowedNamespace(t.Namespace))
            .SelectMany(t => Parameters(t.Type)
                .Where(p => SideEffectServices.Contains(p.ParameterType))
                .Select(p => $"{t.Type.FullName} -> {p.ParameterType.Name}"))
            .Distinct()
            .Order(StringComparer.Ordinal)];

    private static bool IsAllowedNamespace(string? ns)
    {
        var segments = (ns ?? string.Empty).Split('.');
        return segments.Contains("DomainEvents", StringComparer.Ordinal) || segments.Contains("Integration", StringComparer.Ordinal)
            || segments.Contains("Jobs", StringComparer.Ordinal);
    }

    private static IEnumerable<ParameterInfo> Parameters(Type type) =>
        type.GetConstructors(AllMembers).SelectMany(c => c.GetParameters())
            .Concat(type.GetMethods(AllMembers).Where(m => !m.IsDefined(typeof(CompilerGeneratedAttribute))).SelectMany(m => m.GetParameters()));
}

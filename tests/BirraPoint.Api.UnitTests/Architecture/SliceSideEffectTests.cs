using System.Reflection;
using System.Runtime.CompilerServices;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>
/// A slice decides and persists; its side effects (realtime pushes, integration events) belong to the domain-event
/// handlers that run in the same unit of work (FR-131, SC-044). Neither a slice <c>Handler</c> nor any helper of a slice
/// area may take <see cref="IEventPublisher"/> or <see cref="IOutboxPublisher"/>; only the domain-event handlers
/// (<c>*.DomainEvents</c>) and the reactions to integration events (<c>*.Integration</c>) may. The
/// <c>DispatchProgress</c> push is emitted by the host's job observer, outside the module assemblies, and is out of
/// scope of FR-131 (jobs are not aggregate changes).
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
        var offenders = ModuleAssemblyNames
            .Select(Assembly.Load)
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsDefined(typeof(CompilerGeneratedAttribute)) && !IsAllowedNamespace(t))
            .SelectMany(t => Parameters(t)
                .Where(p => SideEffectServices.Contains(p.ParameterType))
                .Select(p => $"{t.FullName} -> {p.ParameterType.Name}"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, $"Slice code publishes side effects directly (FR-131):{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");
    }

    private static bool IsAllowedNamespace(Type type)
    {
        var segments = (type.Namespace ?? string.Empty).Split('.');
        return segments.Contains("DomainEvents", StringComparer.Ordinal) || segments.Contains("Integration", StringComparer.Ordinal);
    }

    private static IEnumerable<ParameterInfo> Parameters(Type type) =>
        type.GetConstructors(AllMembers).SelectMany(c => c.GetParameters())
            .Concat(type.GetMethods(AllMembers).Where(m => !m.IsDefined(typeof(CompilerGeneratedAttribute))).SelectMany(m => m.GetParameters()));
}

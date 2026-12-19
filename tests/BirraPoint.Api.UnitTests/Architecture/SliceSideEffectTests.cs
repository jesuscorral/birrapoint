using System.Reflection;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;

namespace BirraPoint.Api.UnitTests.Architecture;

/// <summary>A slice handler decides and persists; its side effects (realtime pushes, integration events) belong to the
/// domain-event handlers that run in the same unit of work (FR-131, SC-044).</summary>
public sealed class SliceSideEffectTests
{
    private static readonly Type[] SideEffectServices = [typeof(IEventPublisher), typeof(IOutboxPublisher)];

    private static readonly string[] ModuleAssemblyNames =
        ["BirraPoint.Catalog", "BirraPoint.Organization", "BirraPoint.Judging", "BirraPoint.Publication"];

    [Fact]
    public void NoSliceHandlerDependsOnAPublisher()
    {
        var offenders = ModuleAssemblyNames
            .Select(Assembly.Load)
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Name == "Handler" && !t.IsAbstract)
            .SelectMany(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(c => c.GetParameters())
                .Where(p => SideEffectServices.Contains(p.ParameterType))
                .Select(p => $"{t.FullName} -> {p.ParameterType.Name}"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, $"Slice handlers publish side effects directly (FR-131):{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");
    }
}

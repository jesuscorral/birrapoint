using BirraPoint.Common.Domain;
using BirraPoint.Common.Persistence;
using BirraPoint.Judging.Persistence;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Api.UnitTests.Common.Domain;

/// <summary>An aggregate records the domain events it raises and hands them over once (FR-130); the list is runtime
/// state, never persisted.</summary>
public sealed class EntityDomainEventsTests
{
    private sealed record Happened(int Number) : IDomainEvent;

    private sealed class Probe : Entity
    {
        public void Happen(int number) => Raise(new Happened(number));
    }

    [Fact]
    public void CollectsRaisedEventsInOrder()
    {
        var probe = new Probe();

        probe.Happen(1);
        probe.Happen(2);

        Assert.Equal([new Happened(1), new Happened(2)], probe.DomainEvents);
    }

    [Fact]
    public void ANewEntityHasNoEvents() => Assert.Empty(new Probe().DomainEvents);

    [Fact]
    public void ClearDomainEventsEmptiesTheList()
    {
        var probe = new Probe();
        probe.Happen(1);

        probe.ClearDomainEvents();

        Assert.Empty(probe.DomainEvents);
    }

    [Fact]
    public void RejectsANullEvent() => Assert.Throws<ArgumentNullException>(() => new NullProbe().Happen());

    private sealed class NullProbe : Entity
    {
        public void Happen() => Raise(null!);
    }

    [Theory]
    [InlineData(typeof(OrganizationDbContext))]
    [InlineData(typeof(JudgingDbContext))]
    public void TheEventListIsNotMappedByEntityFramework(Type contextType)
    {
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType))!;
        builder.UseNpgsql("Host=localhost");
        using var db = (BirraPointDbContext)Activator.CreateInstance(contextType, builder.Options, null)!;

        var mapped = db.Model.GetEntityTypes()
            .Where(e => typeof(Entity).IsAssignableFrom(e.ClrType))
            .SelectMany(e => e.GetProperties().Select(p => p.Name).Concat(e.GetNavigations().Select(n => n.Name)))
            .Where(n => n.Contains("DomainEvent", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(mapped);
        Assert.DoesNotContain(db.Model.GetEntityTypes(), e => e.ClrType.IsAssignableTo(typeof(IDomainEvent)));
    }
}

namespace BuildingBlocks.Payments.Tests;

/// <summary>The block knows nothing of the application that uses it (FR-209, ADR-0035).</summary>
public sealed class PaymentsIndependenceTests
{
    [Fact]
    public void ReferencesNoHostAssembly()
    {
        var references = typeof(IPaymentGateway).Assembly.GetReferencedAssemblies().Select(a => a.Name!);

        Assert.DoesNotContain(references, name => name.StartsWith("BirraPoint", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PublicSurfaceIsOneNamespaceWithNoProviderType()
    {
        var exported = typeof(IPaymentGateway).Assembly.GetExportedTypes();

        Assert.Equal(["BuildingBlocks.Payments"], exported.Select(t => t.Namespace).Distinct());
        var signatureTypes = exported.SelectMany(t => t.GetMethods())
            .Where(m => m.DeclaringType!.Assembly == typeof(IPaymentGateway).Assembly)
            .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType));
        Assert.DoesNotContain(signatureTypes, t => (t.FullName ?? t.Name).Contains("Stripe.", StringComparison.Ordinal));
    }
}

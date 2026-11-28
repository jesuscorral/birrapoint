using System.Text;

namespace BirraPoint.Api.Extensions;

/// <summary>Schema ids for slice types: every slice names its types <c>Request</c>/<c>Response</c>, so the id is built
/// from the namespace (<c>BirraPoint.Judging.Tables.Create.Response</c> becomes <c>JudgingTablesCreateResponse</c>).</summary>
internal static class OpenApiSchemaIds
{
    private const string RootNamespace = "BirraPoint.";

    public static string FromNamespace(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        var ns = type.Namespace ?? string.Empty;
        if (ns.StartsWith(RootNamespace, StringComparison.Ordinal))
        {
            ns = ns[RootNamespace.Length..];
        }

        var id = new StringBuilder();
        foreach (var segment in ns.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            id.Append(segment);
        }

        return id.Append(type.Name).ToString();
    }
}

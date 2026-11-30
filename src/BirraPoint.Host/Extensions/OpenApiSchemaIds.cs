using System.Text;

namespace BirraPoint.Host.Extensions;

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

        AppendTypeName(id, type);
        return id.ToString();
    }

    // Nested types keep their declaring types in the id; generic types lose the arity suffix (`1) and append
    // their type arguments, so every instantiation gets its own id (R-141-04).
    private static void AppendTypeName(StringBuilder id, Type type)
    {
        var names = new Stack<string>();
        for (var current = type; current is not null; current = current.DeclaringType)
        {
            var name = current.Name;
            var tick = name.IndexOf('`', StringComparison.Ordinal);
            names.Push(tick >= 0 ? name[..tick] : name);
        }

        foreach (var name in names)
        {
            id.Append(name);
        }

        if (!type.IsGenericType)
        {
            return;
        }

        id.Append("Of");
        foreach (var argument in type.GetGenericArguments())
        {
            id.Append(FromNamespace(argument));
        }
    }
}

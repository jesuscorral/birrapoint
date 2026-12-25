using System.Net;

namespace BirraPoint.Organization.JudgeApplications.Jobs;

/// <summary>The decision email texts (FR-222, FR-228). They never quote what the judge wrote.</summary>
internal static class ApplicationDecisionEmails
{
    public static (string Subject, string Body) Build(string competitionName, bool accepted, string applicationsUrl)
    {
        var result = accepted ? "aceptada" : "rechazada";
        var next = accepted
            ? "Ya formas parte del jurado. Cuando te asignen una mesa la verás en tu espacio de juez."
            : "El organizador puede revisar esta decisión hasta que comience la cata.";
        var subject = $"Tu solicitud como juez en {competitionName} ha sido {result}";
        var body = $"""
            <p>Tu solicitud para participar como juez en <strong>{WebUtility.HtmlEncode(competitionName)}</strong> ha sido <strong>{result}</strong>.</p>
            <p>{next}</p>
            <p><a href="{WebUtility.HtmlEncode(applicationsUrl)}">Ver mis solicitudes</a></p>
            """;
        return (subject, body);
    }
}

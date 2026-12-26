using System.Net;

namespace BirraPoint.Organization.Entries.Jobs;

/// <summary>The confirmation email text (FR-244). It names the beers and never a blind code (FR-245).</summary>
internal static class EntryConfirmationEmail
{
    public static (string Subject, string Body) Build(
        string competitionName, string brewerName, IEnumerable<(string BeerName, string StyleCode)> beers, string myBeersUrl)
    {
        var items = string.Concat(beers.Select(beer =>
            $"<li>{WebUtility.HtmlEncode(beer.BeerName)} (estilo {WebUtility.HtmlEncode(beer.StyleCode)})</li>"));
        var subject = $"Inscripción recibida: {competitionName}";
        var body = $"""
            <p>Hola, {WebUtility.HtmlEncode(brewerName)}:</p>
            <p>Hemos registrado estas cervezas en <strong>{WebUtility.HtmlEncode(competitionName)}</strong>:</p>
            <ul>{items}</ul>
            <p>Mientras la inscripción esté abierta, puedes corregirlas o retirarlas en <a href="{WebUtility.HtmlEncode(myBeersUrl)}">Mis cervezas</a>.
            Después, ponte en contacto con la organización del concurso.</p>
            """;
        return (subject, body);
    }
}

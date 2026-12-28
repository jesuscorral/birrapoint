using System.Globalization;
using System.Net;

namespace BirraPoint.Organization.EntryPayments.Jobs;

/// <summary>What the refund notices tell about a payment. Never a blind code (FR-245).</summary>
internal sealed record RefundNotice(
    string CompetitionName, string BrewerName, string BrewerEmail, IReadOnlyList<string> Beers, long TotalCents);

/// <summary>The texts of the refund notices (FR-319).</summary>
internal static class RefundNoticeEmails
{
    /// <summary>Carries the reference with which the charge is found in Stripe.</summary>
    public static (string Subject, string Body) ForOrganizer(RefundNotice notice, string? paymentReference) =>
        ($"Tienes que devolver un pago: {notice.CompetitionName}",
        $"""
            <p>Hemos recibido un pago de <strong>{Euros(notice.TotalCents)}</strong> en <strong>{Text(notice.CompetitionName)}</strong> cuyas cervezas no se han podido inscribir, porque el pago llegó cuando ya no se podían aceptar.</p>
            <p>Cervecero: {Text(notice.BrewerName)} ({Text(notice.BrewerEmail)})</p>
            <p>Cervezas:</p>
            {List(notice.Beers)}
            <p>El dinero está en tu cuenta de Stripe y BirraPoint no lo devuelve automáticamente. Busca allí el pago <strong>{Text(paymentReference ?? "sin referencia")}</strong> y devuélvelo entero.</p>
            """);

    public static (string Subject, string Body) ForBrewer(RefundNotice notice) =>
        ($"Tu pago no ha podido inscribir tus cervezas: {notice.CompetitionName}",
        $"""
            <p>Hola, {Text(notice.BrewerName)}:</p>
            <p>Hemos recibido tu pago de <strong>{Euros(notice.TotalCents)}</strong> en <strong>{Text(notice.CompetitionName)}</strong>, pero estas cervezas no se han inscrito, porque el pago llegó cuando ya no se podían aceptar:</p>
            {List(notice.Beers)}
            <p>La organización del concurso tiene que devolverte el dinero y ya está avisada. No hace falta que hagas nada; si tarda, ponte en contacto con ella.</p>
            """);

    private static string List(IEnumerable<string> beers) =>
        $"<ul>{string.Concat(beers.Select(beer => $"<li>{Text(beer)}</li>"))}</ul>";

    private static string Euros(long cents) =>
        string.Create(CultureInfo.InvariantCulture, $"{cents / 100},{cents % 100:00} €");

    private static string Text(string value) => WebUtility.HtmlEncode(value);
}

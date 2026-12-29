using System.Globalization;
using BirraPoint.Organization.Domain;
using ClosedXML.Excel;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>Writes the organizer's file of entries (FR-342). A text set as a value is never read as a formula (FR-343).</summary>
internal static class RegistrationsWorkbook
{
    private const string DateFormat = "dd/mm/yyyy";
    private const string TimeFormat = "dd/mm/yyyy hh:mm";

    /// <summary>The first year that a spreadsheet has dates for.</summary>
    private const int FirstYear = 1900;

    // Fixed widths: measuring the texts would depend on the fonts of the machine.
    private static readonly (string Header, double Width, Func<CompetitionRegistration, DateTimeOffset, XLCellValue> Value, string? Format)[] Columns =
    [
        ("Código ciego", 14, (r, _) => r.Entry.BlindCode, null),
        ("Estado", 18, (r, now) => StatusText(r.StatusAt(now)), null),
        ("Estado del pago", 22, (r, now) => PaymentText(r.PaymentStatusAt(now)), null),
        ("Importe (€)", 12, (r, _) => r.Payment is { } p ? p.UnitPriceCents / 100m : Blank.Value, "0.00"),
        ("Fecha del pago", 18, (r, _) => Moment(r.Payment?.ConfirmedAt), TimeFormat),
        ("Referencia del pago", 32, (r, _) => Text(r.Payment?.PaymentIntentId), null),
        ("Cervecero", 28, (r, _) => r.Brewer.Name, null),
        ("Correo electrónico", 32, (r, _) => r.Brewer.Email, null),
        ("Teléfono", 16, (r, _) => Text(r.Brewer.Phone), null),
        ("Fecha de nacimiento", 20, (r, _) => Day(r.Brewer.DateOfBirth), DateFormat),
        ("N.º de socio ACCE", 18, (r, _) => Text(r.Brewer.AcceMemberNumber), null),
        ("Cerveza", 28, (r, _) => Text(r.Entry.BeerName), null),
        ("Categoría", 24, (r, _) => Text(r.CategoryName), null),
        ("Código de estilo", 16, (r, _) => r.Entry.StyleCode, null),
        ("Estilo", 28, (r, _) => r.StyleName, null),
        ("Alcohol (% vol.)", 16, (r, _) => r.Entry.AbvPercent, "0.0#"),
        ("Fecha de elaboración", 20, (r, _) => Day(r.Entry.BrewDate), DateFormat),
        ("Fecha de embotellado", 20, (r, _) => Day(r.Entry.BottlingDate), DateFormat),
        ("Maltas", 32, (r, _) => Text(r.Entry.Malts), null),
        ("Lúpulos", 32, (r, _) => Text(r.Entry.Hops), null),
        ("Levadura", 24, (r, _) => Text(r.Entry.Yeast), null),
        ("Otros ingredientes", 32, (r, _) => Text(r.Entry.OtherIngredients), null),
        ("Instrucciones de entrada", 32, (r, _) => Text(r.Entry.EntryInstructions), null),
        ("Colaboradores", 36, (r, _) => Text(string.Join(", ", r.Entry.Collaborators.Select(c => c.Email).Order(StringComparer.Ordinal))), null),
        ("Fecha de inscripción", 20, (r, _) => Moment(r.Entry.SubmittedAt), TimeFormat),
    ];

    public static byte[] Write(IReadOnlyList<CompetitionRegistration> registrations, DateTimeOffset now)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Inscripciones");
        for (var c = 0; c < Columns.Length; c++)
        {
            var (header, width, value, format) = Columns[c];
            var column = sheet.Column(c + 1);
            column.Width = width;
            if (format is not null)
            {
                column.Style.NumberFormat.Format = format;
            }

            sheet.Cell(1, c + 1).Value = header;
            for (var r = 0; r < registrations.Count; r++)
            {
                sheet.Cell(r + 2, c + 1).Value = Verbatim(value(registrations[r], now));
            }
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Range(1, 1, registrations.Count + 1, Columns.Length).SetAutoFilter();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>A leading apostrophe marks a text in a spreadsheet and is not kept, so one that was written is doubled.</summary>
    private static XLCellValue Verbatim(XLCellValue value) =>
        value.IsText && value.GetText().StartsWith('\'') ? "'" + value.GetText() : value;

    private static XLCellValue Text(string? value) => string.IsNullOrEmpty(value) ? Blank.Value : value;

    /// <summary>A date no spreadsheet can hold is written as text, so that one typo does not cost the whole file.</summary>
    private static XLCellValue Day(DateOnly? date) => date switch
    {
        null => Blank.Value,
        { Year: < FirstYear } old => old.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        { } day => day.ToDateTime(TimeOnly.MinValue),
    };

    private static XLCellValue Moment(DateTimeOffset? moment) =>
        moment is { } value ? RegistrationWindow.LocalTime(value) : Blank.Value;

    private static string StatusText(BeerEntryStatus status) => status switch
    {
        BeerEntryStatus.Registered => "Inscrita",
        BeerEntryStatus.Withdrawn => "Retirada",
        BeerEntryStatus.PendingPayment => "Pendiente de pago",
        BeerEntryStatus.Expired => "Caducada",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string PaymentText(OrganizerPaymentStatus status) => status switch
    {
        OrganizerPaymentStatus.Free => "Gratis",
        OrganizerPaymentStatus.Pending => "Pendiente",
        OrganizerPaymentStatus.Paid => "Pagado",
        OrganizerPaymentStatus.Expired => "Caducado",
        OrganizerPaymentStatus.Cancelled => "Cancelado",
        OrganizerPaymentStatus.RefundDue => "Pendiente de devolver",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}

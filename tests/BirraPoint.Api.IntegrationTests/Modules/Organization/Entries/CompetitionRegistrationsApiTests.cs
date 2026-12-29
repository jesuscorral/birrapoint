using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;
using BirraPoint.Api.IntegrationTests.TestHost;
using ClosedXML.Excel;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.MyBeersApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>What the organizer sees and exports of the entries of a competition (US79, US80).</summary>
public sealed class CompetitionRegistrationsApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string[] RowKeys =
    [
        "beerName", "blindCode", "brewerEmail", "brewerName", "categoryName", "id", "paymentStatus", "status", "styleCode", "styleName",
    ];

    private static readonly Dictionary<string, string> StatusInFile = new(StringComparer.Ordinal)
    {
        ["Registered"] = "Inscrita",
        ["Withdrawn"] = "Retirada",
        ["PendingPayment"] = "Pendiente de pago",
        ["Expired"] = "Caducada",
    };

    private static readonly Dictionary<string, string> PaymentInFile = new(StringComparer.Ordinal)
    {
        ["Free"] = "Gratis",
        ["Pending"] = "Pendiente",
        ["Paid"] = "Pagado",
        ["Expired"] = "Caducado",
        ["Cancelled"] = "Cancelado",
        ["RefundDue"] = "Pendiente de devolver",
    };

    private static string PathOf(Guid competitionId) => $"/api/v1/competitions/{competitionId}/registrations";

    private static async Task<List<JsonElement>> ListAsync(HttpClient organizer, Guid competitionId) =>
        [.. (await GetJsonAsync(organizer, PathOf(competitionId))).EnumerateArray()];

    /// <summary>The rows of the file by blind code, each one by column name.</summary>
    private static async Task<Dictionary<string, Dictionary<string, XLCellValue>>> ExportAsync(HttpClient organizer, Guid competitionId)
    {
        using var response = await organizer.GetAsync(Urls.Rel(PathOf(competitionId) + "/export"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        await using var stream = await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(stream);
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.DoesNotContain(sheet.CellsUsed(), c => c.HasFormula);
        var columns = sheet.Row(1).CellsUsed().ToDictionary(c => c.Address.ColumnNumber, c => c.GetText());
        return sheet.RowsUsed().Skip(1).ToDictionary(
            row => row.Cell(1).GetText(),
            row => columns.ToDictionary(c => c.Value, c => row.Cell(c.Key).Value, StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task EveryStatusIsTheSameInTheListTheFileAndTheBrewersView()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: 2);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var refund = await RegisterPaidAsync(brewer, competition);
        await ElapseAsync(factory, refund.Id, 36);
        var paid = await RegisterPaidAsync(brewer, competition, beers: 2);
        await PayAsync(factory, paid.Id);
        // Too late, and its place is taken.
        await PayAsync(factory, refund.Id);
        await WithdrawOkAsync(brewer, paid.Beers[1]);
        // Its time ended, but nothing has marked it.
        var expired = await RegisterPaidAsync(brewer, competition);
        await ElapseAsync(factory, expired.Id, 36);
        var cancelled = await RegisterPaidAsync(brewer, competition);
        using (var cancel = await PostAsync(brewer, cancelled.Id, "cancel"))
        {
            Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        }

        var pending = await RegisterPaidAsync(brewer, competition);

        var rows = await ListAsync(organizer, competition.Id);

        Assert.Equal(
            new Dictionary<Guid, (string?, string?)>
            {
                [pending.Beers[0]] = ("PendingPayment", "Pending"),
                [paid.Beers[0]] = ("Registered", "Paid"),
                [paid.Beers[1]] = ("Withdrawn", "Paid"),
                [expired.Beers[0]] = ("Expired", "Expired"),
                [cancelled.Beers[0]] = ("Withdrawn", "Cancelled"),
                [refund.Beers[0]] = ("Expired", "RefundDue"),
            },
            rows.ToDictionary(r => r.GetProperty("id").GetGuid(), r => (Text(r, "status"), Text(r, "paymentStatus"))));
        var file = await ExportAsync(organizer, competition.Id);
        Assert.Equal(rows.Count, file.Count);
        var reference = (await PaidEntriesApi.StoredAsync(factory, paid.Id)).PaymentIntentId;
        foreach (var row in rows)
        {
            var mine = await MineAsync(brewer, row.GetProperty("id").GetGuid());
            Assert.Equal(Text(mine, "status"), Text(row, "status"));
            if (mine.GetProperty("payment") is { ValueKind: JsonValueKind.Object } payment)
            {
                Assert.Equal(Text(payment, "status"), Text(row, "paymentStatus"));
            }

            var inFile = file[Text(row, "blindCode")!];
            Assert.Equal(StatusInFile[Text(row, "status")!], inFile["Estado"].GetText());
            Assert.Equal(PaymentInFile[Text(row, "paymentStatus")!], inFile["Estado del pago"].GetText());
            Assert.Equal(8.5, inFile["Importe (€)"].GetNumber());
            var charged = Text(row, "paymentStatus") is "Paid" or "RefundDue";
            Assert.Equal(charged, inFile["Fecha del pago"].IsDateTime);
            Assert.Equal(charged, inFile["Referencia del pago"].IsText);
        }

        var paidCode = Text(rows.Single(r => r.GetProperty("id").GetGuid() == paid.Beers[0]), "blindCode")!;
        Assert.Equal(reference, file[paidCode]["Referencia del pago"].GetText());

        // The table board is still offered only what is registered (FR-345).
        var forTables = await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/entries");
        Assert.Equal([paid.Beers[0]], forTables.EnumerateArray().Select(e => e.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task ARowCarriesTheBrewerAndTheBeerAndAFreeOneSaysSo()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var beer = Beer(competition, "Lupulo Feroz");
        beer["brewDate"] = "2026-05-04";
        beer["malts"] = "Pale";
        beer["collaboratorEmails"] = new[] { "zoe@brew.example", "ana@brew.example" };
        await RegisterOneAsync(brewer, competition.Slug, beer);

        var row = Assert.Single(await ListAsync(organizer, competition.Id));
        var inFile = Assert.Single(await ExportAsync(organizer, competition.Id)).Value;

        Assert.Equal(RowKeys, Keys(row));
        Assert.Equal(
            ("Ana Gomez", account.Email, "Lupulo Feroz", "Lupuladas", "21A", "Registered", "Free"),
            (Text(row, "brewerName"), Text(row, "brewerEmail"), Text(row, "beerName"), Text(row, "categoryName"),
                Text(row, "styleCode"), Text(row, "status"), Text(row, "paymentStatus")));
        Assert.Equal(
            [
                "Código ciego", "Estado", "Estado del pago", "Importe (€)", "Fecha del pago", "Referencia del pago",
                "Cervecero", "Correo electrónico", "Teléfono", "Fecha de nacimiento", "N.º de socio ACCE",
                "Cerveza", "Categoría", "Código de estilo", "Estilo", "Alcohol (% vol.)", "Fecha de elaboración",
                "Fecha de embotellado", "Maltas", "Lúpulos", "Levadura", "Otros ingredientes", "Instrucciones de entrada",
                "Colaboradores", "Fecha de inscripción",
            ],
            inFile.Keys);
        Assert.Equal("Gratis", inFile["Estado del pago"].GetText());
        Assert.True(inFile["Importe (€)"].IsBlank);
        Assert.Equal(("Ana Gomez", account.Email, "600111222", "1423"), (
            inFile["Cervecero"].GetText(), inFile["Correo electrónico"].GetText(), inFile["Teléfono"].GetText(), inFile["N.º de socio ACCE"].GetText()));
        Assert.Equal(new DateOnly(1988, 3, 9), DateOnly.FromDateTime(inFile["Fecha de nacimiento"].GetDateTime()));
        Assert.Equal(new DateOnly(2026, 5, 4), DateOnly.FromDateTime(inFile["Fecha de elaboración"].GetDateTime()));
        Assert.Equal(6.2, inFile["Alcohol (% vol.)"].GetNumber());
        Assert.Equal(("Lupuladas", "21A", Text(row, "styleName"), "Pale"), (
            inFile["Categoría"].GetText(), inFile["Código de estilo"].GetText(), inFile["Estilo"].GetText(), inFile["Maltas"].GetText()));
        Assert.Equal("ana@brew.example, zoe@brew.example", inFile["Colaboradores"].GetText());
        Assert.True(inFile["Fecha de inscripción"].IsDateTime);
    }

    /// <summary>One odd value must neither run in the organizer's spreadsheet nor leave them without the file (FR-343).</summary>
    [Fact]
    public async Task WhatABrewerWroteIsTextAndNeverBreaksTheFile()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var beer = Beer(competition, "=HYPERLINK(\"https://evil.example\")");
        beer["malts"] = "'+1+1";
        beer["hops"] = "Citra\u0001";
        // A year typed by mistake, which a spreadsheet has no date for.
        beer["brewDate"] = "0020-05-04";
        await RegisterOneAsync(brewer, competition.Slug, beer);

        var row = Assert.Single(await ExportAsync(organizer, competition.Id)).Value;

        Assert.Equal("=HYPERLINK(\"https://evil.example\")", row["Cerveza"].GetText());
        Assert.Equal("'+1+1", row["Maltas"].GetText());
        Assert.StartsWith("Citra", row["Lúpulos"].GetText(), StringComparison.Ordinal);
        Assert.Equal("04/05/0020", row["Fecha de elaboración"].GetText());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/export")]
    public async Task OnlyTheOrganizerOfTheCompetitionReadsIt(string action)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var anonymous = factory.CreateClient();
        using var judge = ClientFor(factory, NewAccount("judge"), "JUDGE");
        using var brewer = ClientFor(factory, NewAccount());
        using var other = OrganizerClient(factory);

        async Task<HttpStatusCode> StatusAsync(HttpClient client)
        {
            using var response = await client.GetAsync(Urls.Rel(PathOf(competition.Id) + action), TestContext.Current.CancellationToken);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(anonymous));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(judge));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(brewer));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(other));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(organizer));
    }
}

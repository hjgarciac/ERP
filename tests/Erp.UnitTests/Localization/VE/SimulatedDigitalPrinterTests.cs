using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.VE.Documents;
using Erp.Localization.VE.Fiscal;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Erp.UnitTests.Localization.VE;

/// <summary>Factura digital de Venezuela con la imprenta simulada (ADR-0042).</summary>
public sealed class SimulatedDigitalPrinterTests
{
    private static readonly DateTimeOffset IssuedAt = new(2027, 5, 3, 2, 0, 0, TimeSpan.Zero);

    private static readonly FiscalTax Vat = new("iva", 16m, 100m, 16m, false);

    private readonly FixedClock _clock = new() { Now = IssuedAt };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private VenezuelanFiscalAdapter Adapter => new(_clock, new NoNetwork(), Options.Create(new PrinterSimulatorOptions()));

    [Theory]
    [InlineData(null, FiscalOutcome.Accepted, FiscalOutcome.Accepted)]
    [InlineData("accept", FiscalOutcome.Accepted, FiscalOutcome.Accepted)]
    [InlineData("reject", FiscalOutcome.Rejected, FiscalOutcome.Rejected)]
    [InlineData("delay", FiscalOutcome.Pending, FiscalOutcome.Accepted)]
    [InlineData("lost_response", FiscalOutcome.NoResponse, FiscalOutcome.Accepted)]
    [InlineData("outage", FiscalOutcome.Unavailable, FiscalOutcome.Unavailable)]
    public async Task Each_scenario_always_answers_the_same_to_the_same_document(string? scenario, FiscalOutcome submitted, FiscalOutcome queried)
    {
        var (payload, connection) = (Payload(), Connection(scenario));

        var first = (await Adapter.SubmitAsync(payload, connection, Ct)).Value;
        var again = (await Adapter.SubmitAsync(payload, connection, Ct)).Value;
        var asked = (await Adapter.QueryStatusAsync(payload.Track(first.TrackingId), connection, Ct)).Value;

        (first.Outcome, again.Outcome, asked.Outcome).ShouldBe((submitted, submitted, queried));
        (again.TrackingId, again.Receipt?.ControlNumber).ShouldBe((first.TrackingId, first.Receipt?.ControlNumber));
        first.Transition.ShouldBe(submitted switch
        {
            FiscalOutcome.Accepted => VenezuelanDocumentStates.Assign,
            FiscalOutcome.Rejected => VenezuelanDocumentStates.Reject,
            _ => null,
        });
    }

    [Fact]
    public async Task An_accepted_document_has_a_control_number_and_what_the_printer_must_show()
    {
        var payload = Payload();
        var receipt = (await Adapter.SubmitAsync(payload, Connection(null), Ct)).Value.Receipt.ShouldNotBeNull();
        var asked = (await Adapter.QueryStatusAsync(payload.Track(null), Connection("delay"), Ct)).Value.Receipt.ShouldNotBeNull();

        receipt.ControlNumber!.ShouldMatch(@"^00-\d{8}$");
        asked.ControlNumber.ShouldBe(receipt.ControlNumber);
        asked.Content.ToArray().ShouldBe(receipt.Content.ToArray());
        receipt.Details.Keys.ShouldBe(PrinterDetails.All, ignoreOrder: true);
        receipt.Details[PrinterDetails.AssignedOn].ShouldBe("02/05/2027", "A las 2:00 UTC en Venezuela todavía es el día anterior.");

        var xml = Encoding.UTF8.GetString(receipt.Content.Span);
        XDocument.Parse(xml).Root!.Element("NumeroControl")!.Value.ShouldBe(receipt.ControlNumber);
        foreach (var text in new[] { xml, receipt.QrContent! })
        {
            text.ShouldContain("SIMULADO, SIN VALIDEZ FISCAL");
            text.ShouldNotContain("http");
            text.ShouldNotContain("seniat", Case.Insensitive);
        }
    }

    [Fact]
    public void Different_documents_have_different_control_numbers_within_the_range()
    {
        var numbers = Enumerable.Range(0, 200).Select(_ => SimulatedDigitalPrinter.ControlOf(Guid.CreateVersion7())).ToList();

        numbers.ShouldAllBe(n => n.Length == 11 && string.CompareOrdinal(n, "00-00000001") >= 0);
        numbers.Distinct().Count().ShouldBe(200);
    }

    [Fact]
    public async Task An_outage_with_minutes_ends()
    {
        var (payload, connection) = (Payload(), Connection("outage", minutes: "30"));

        _clock.Now = IssuedAt.AddMinutes(29);
        (await Adapter.SubmitAsync(payload, connection, Ct)).Value.Outcome.ShouldBe(FiscalOutcome.Unavailable);

        _clock.Now = IssuedAt.AddMinutes(30);
        (await Adapter.SubmitAsync(payload, connection, Ct)).Value.Outcome.ShouldBe(FiscalOutcome.Accepted);
    }

    [Theory]
    [InlineData("other", null)]
    [InlineData("outage", "0")]
    [InlineData("outage", "1441")]
    [InlineData("outage", "media hora")]
    public async Task A_scenario_that_does_not_exist_fails_the_test_and_the_submission(string scenario, string? minutes)
    {
        var connection = Connection(scenario, minutes);

        (await Adapter.TestAsync(connection, Ct)).Error.Code.ShouldBe("localization.ve.simulator_scenario_invalid");
        (await Adapter.SubmitAsync(Payload(), connection, Ct)).Error.Code.ShouldBe("localization.ve.simulator_scenario_invalid");
    }

    [Theory]
    [InlineData("ve_simulated", FiscalEnvironment.Test)]
    [InlineData("ve_simulated", FiscalEnvironment.Production)]
    [InlineData("simulated", FiscalEnvironment.Simulated)]
    public async Task Without_a_real_printer_no_control_number_is_given(string provider, FiscalEnvironment environment)
    {
        var connection = Connection(null) with { Provider = provider, Environment = environment };

        (await Adapter.SubmitAsync(Payload(), connection, Ct)).Error.ShouldBe(VenezuelanFiscalAdapter.ProviderUnknown);
        (await Adapter.QueryStatusAsync(Payload().Track(null), connection, Ct)).Error.ShouldBe(VenezuelanFiscalAdapter.ProviderUnknown);
        (await Adapter.TestAsync(connection, Ct)).Error.ShouldBe(VenezuelanFiscalAdapter.ProviderUnknown);
    }

    [Fact]
    public void Only_sales_invoices_and_notes_are_transmitted_and_delivered()
    {
        foreach (var type in new[] { "sales.invoice", "sales.credit_note", "sales.debit_note" })
        {
            Adapter.DeliveryOf(type)!.Transition.ShouldBe(VenezuelanDocumentStates.Deliver);
        }

        foreach (var type in new[] { "sales.order", "sales.pos_ticket", "purchasing.withholding_certificate" })
        {
            (Adapter.Handles(type), Adapter.DeliveryOf(type)).ShouldBe((false, null));
        }
    }

    [Fact]
    public void A_document_that_lacks_what_the_rule_asks_for_is_not_built()
    {
        var document = Document();

        Adapter.Build(document).IsSuccess.ShouldBeTrue();
        Adapter.Build(document with { Party = null }).Error.ShouldBe(VenezuelanFiscalAdapter.Invalid);
        Adapter.Build(document with { LegalType = null }).Error.ShouldBe(VenezuelanFiscalAdapter.Invalid);
        Adapter.Build(document with { Company = Company(address: null) }).Error.ShouldBe(VenezuelanFiscalAdapter.IssuerIncomplete);
        Adapter.Build(document with { Company = Company(checkDigit: null) }).Error.ShouldBe(VenezuelanFiscalAdapter.IssuerIncomplete);
    }

    [Fact]
    public void In_bolivares_it_has_one_set_of_amounts_and_marks_what_is_exempt()
    {
        var sent = Content(Document());

        sent.GetProperty("issuer").GetProperty("rif").GetString().ShouldBe("J123456784");
        sent.GetProperty("issuer").GetProperty("address").GetString().ShouldBe("Av. Uno, Caracas");
        sent.GetProperty("customer").GetProperty("id").GetString().ShouldBe("J876543213");
        sent.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("Code").GetString(), l.GetProperty("exempt").GetBoolean()))
            .ShouldBe([("SKU-1", false), ("SKU-2", true)]);
        var amounts = sent.GetProperty("amounts").EnumerateArray().ShouldHaveSingleItem();
        (Number(amounts, "net"), Number(amounts, "exempt"), Number(amounts, "total")).ShouldBe((150m, 50m, 166m));
    }

    /// <summary>A 36,123 Bs (tasa de ejemplo).</summary>
    [Fact]
    public void In_foreign_currency_every_amount_also_goes_in_bolivares()
    {
        var amounts = Content(Document() with { Currency = "USD", ExchangeRate = 36.123m }).GetProperty("amounts").EnumerateArray().ToList();

        amounts.Select(a => (a.GetProperty("currency").GetString(), Number(a, "net"), Number(a, "exempt"), Number(a, "total"))).ShouldBe(
        [
            ("USD", 150m, 50m, 166m),
            ("VES", 5418.45m, 1806.15m, 5996.42m),
        ]);
        var tax = amounts[1].GetProperty("taxes").EnumerateArray().ShouldHaveSingleItem();
        (Number(tax, "base"), Number(tax, "amount")).ShouldBe((3612.30m, 577.97m));
    }

    [Fact]
    public void A_formal_taxpayer_says_so_and_marks_nothing_as_exempt()
    {
        var sent = Content(Document() with { Company = Company(regime: "formal") });

        sent.GetProperty("issuer").GetProperty("formalTaxpayer").GetBoolean().ShouldBeTrue();
        sent.GetProperty("lines").EnumerateArray().ShouldAllBe(l => !l.GetProperty("exempt").GetBoolean());
        Number(sent.GetProperty("amounts")[0], "exempt").ShouldBe(0m);
    }

    [Fact]
    public void A_note_says_the_number_control_number_and_amount_of_what_it_corrects()
    {
        var corrected = new FiscalReference(Guid.NewGuid(), "sales.invoice", "FV-1", new DateOnly(2027, 5, 1))
        {
            ControlNumber = "00-00000007", Total = 166m, Currency = "VES",
        };

        var reference = Content(Document() with { DocumentType = "sales.credit_note", LegalType = "03", References = [corrected] })
            .GetProperty("corrects").EnumerateArray().ShouldHaveSingleItem();

        (reference.GetProperty("Number").GetString(), reference.GetProperty("ControlNumber").GetString(), Number(reference, "Total"))
            .ShouldBe(("FV-1", "00-00000007", 166m));
    }

    [Theory]
    [InlineData("none", AnnulmentDecision.Void)]
    [InlineData(VenezuelanDocumentStates.Issued, AnnulmentDecision.Void)]
    [InlineData(VenezuelanDocumentStates.Rejected, AnnulmentDecision.Void)]
    [InlineData(VenezuelanDocumentStates.Contingency, AnnulmentDecision.Void)]
    [InlineData(VenezuelanDocumentStates.Assigned, AnnulmentDecision.CreditNote)]
    [InlineData(VenezuelanDocumentStates.Delivered, AnnulmentDecision.CreditNote)]
    public async Task Only_without_a_control_number_it_can_be_voided(string status, AnnulmentDecision expected) =>
        (await new VenezuelanAnnulmentPolicy().DecideAsync(
            new AnnulmentRequest(null, Guid.NewGuid(), Guid.NewGuid(), "sales.invoice", status, new DateOnly(2027, 5, 2), IssuedAt), Ct)).ShouldBe(expected);

    private JsonElement Content(FiscalDocument document) =>
        JsonDocument.Parse(Adapter.Build(document).Value.Content).RootElement.Clone();

    private static decimal Number(JsonElement item, string field) => item.GetProperty(field).GetDecimal();

    private static FiscalPayload Payload() =>
        new(Guid.Parse("019b0000-0000-7000-8000-00000000000a"), "sales.invoice", "application/json", new byte[] { 1 }, "x", "FV-1", IssuedAt);

    private static FiscalConnection Connection(string? scenario, string? minutes = null)
    {
        var settings = new Dictionary<string, string>();
        if (scenario is not null)
        {
            settings[SimulatedDigitalPrinter.ScenarioField] = scenario;
        }

        if (minutes is not null)
        {
            settings[SimulatedDigitalPrinter.OutageMinutesField] = minutes;
        }

        return new FiscalConnection(
            Guid.NewGuid(), Guid.NewGuid(), SimulatedDigitalPrinter.Code, FiscalEnvironment.Simulated, settings, new Dictionary<string, string>());
    }

    private static CompanyProfile Company(string? address = "Av. Uno, Caracas", string? checkDigit = "4", string regime = "ordinary")
    {
        var ext = new Dictionary<string, string> { ["ve.vat_regime"] = regime };
        if (address is not null)
        {
            ext["ve.fiscal_address"] = address;
        }

        return new CompanyProfile(
            Guid.NewGuid(), "Empresa", "VE", "VES", new CompanyFiscalData("ve_rif", "J12345678", checkDigit, JsonSerializer.Serialize(ext)),
            new ActivePackage("ve", new SemanticVersion(0, 5, 0)));
    }

    private static FiscalDocument Document() => new(
        Guid.NewGuid(), Company(), "sales.invoice", "01", "FV-1", new DateOnly(2027, 5, 2), IssuedAt, "issued", false,
        new FiscalParty(Guid.NewGuid(), "Cliente", "ve_rif", "J87654321", "3", Array.Empty<string>().ToLookup(a => a)),
        "VES", 1m,
        [
            new FiscalLine(1, "Gravado", 1m, "unit", 100m, 0m, 100m, 116m, "ve.general", null, [Vat]) { Code = "SKU-1" },
            new FiscalLine(2, "Exento", 1m, "unit", 50m, 0m, 50m, 50m, "ve.exempt", null, []) { Code = "SKU-2" },
        ],
        [Vat], 150m, 16m, 0m, 0m, 166m, 166m, [], "{}");

    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Esta imprenta contesta sola.</summary>
    private sealed class NoNetwork : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("La imprenta simulada no usa la red.");
    }
}

using System.Text;
using System.Xml.Linq;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.CO.Documents;
using Erp.Localization.CO.Fiscal;
using Erp.SharedKernel.Results;

namespace Erp.UnitTests.Localization.CO;

public sealed class SimulatedEInvoicingTests
{
    private static readonly DateTimeOffset IssuedAt = new(2026, 12, 23, 15, 0, 0, TimeSpan.Zero);

    private readonly FixedClock _clock = new() { Now = IssuedAt };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ColombianFiscalAdapter Adapter => new(_clock);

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
        again.TrackingId.ShouldBe(first.TrackingId);
        first.Messages.ShouldBe(again.Messages);
    }

    [Fact]
    public async Task Only_an_accepted_document_is_validated_and_a_rejected_one_says_why()
    {
        (await Adapter.SubmitAsync(Payload(), Connection("accept"), Ct)).Value.Transition.ShouldBe(ColombianDocumentStates.Validate);
        (await Adapter.SubmitAsync(Payload(), Connection("delay"), Ct)).Value.Transition.ShouldBeNull();

        var rejected = (await Adapter.SubmitAsync(Payload(), Connection("reject"), Ct)).Value;
        rejected.Transition.ShouldBe(ColombianDocumentStates.Reject);
        rejected.Messages.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task What_the_simulator_returns_says_it_is_simulated_and_never_points_to_the_authority()
    {
        var accepted = (await Adapter.SubmitAsync(Payload(), Connection(null), Ct)).Value;
        accepted.TrackingId!.ShouldStartWith("SIMULADO-");

        var receipt = accepted.Receipt.ShouldNotBeNull();
        receipt.UniqueCode!.ShouldStartWith("SIMULADO-");
        receipt.ContentType.ShouldBe("application/xml");
        var xml = Encoding.UTF8.GetString(receipt.Content.Span);
        XDocument.Parse(xml).Root!.Element("CodigoUnico")!.Value.ShouldBe(receipt.UniqueCode);
        foreach (var text in new[] { xml, receipt.QrContent! })
        {
            text.ShouldContain("SIMULADO, SIN VALIDEZ FISCAL");
            text.ShouldContain("FV-1");
            text.ShouldNotContain("http");
            text.ShouldNotContain("dian", Case.Insensitive);
        }
    }

    [Fact]
    public async Task Only_an_accepted_document_has_a_receipt_and_it_is_the_same_when_it_is_asked_about_later()
    {
        var payload = Payload();
        var late = (await Adapter.SubmitAsync(payload, Connection("delay"), Ct)).Value;
        late.Receipt.ShouldBeNull();
        (await Adapter.SubmitAsync(payload, Connection("reject"), Ct)).Value.Receipt.ShouldBeNull();

        var asked = (await Adapter.QueryStatusAsync(payload.Track(late.TrackingId), Connection("delay"), Ct)).Value.Receipt.ShouldNotBeNull();
        var direct = (await Adapter.SubmitAsync(payload, Connection("accept"), Ct)).Value.Receipt.ShouldNotBeNull();
        (asked.UniqueCode, asked.QrContent).ShouldBe((direct.UniqueCode, direct.QrContent));
        asked.Content.ToArray().ShouldBe(direct.Content.ToArray());
    }

    [Fact]
    public void Every_electronic_document_is_delivered_to_the_party_except_the_support_document()
    {
        Adapter.DeliveryOf("sales.invoice")!.Transition.ShouldBe(ColombianDocumentStates.Deliver);
        Adapter.DeliveryOf("sales.credit_note").ShouldNotBeNull();
        Adapter.DeliveryOf("purchasing.support_document").ShouldBeNull();
        Adapter.DeliveryOf("sales.order").ShouldBeNull();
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
    [InlineData("outage", "-5")]
    [InlineData("outage", "1441")]
    [InlineData("outage", "media hora")]
    public async Task A_scenario_that_does_not_exist_fails_the_test_and_the_submission(string scenario, string? minutes)
    {
        var connection = Connection(scenario, minutes);

        (await Adapter.TestAsync(connection, Ct)).Error.Code.ShouldBe("localization.co.simulator_scenario_invalid");
        (await Adapter.SubmitAsync(Payload(), connection, Ct)).Error.Code.ShouldBe("localization.co.simulator_scenario_invalid");
    }

    [Theory]
    [InlineData("simulated", FiscalEnvironment.Test)]
    [InlineData("simulated", FiscalEnvironment.Production)]
    [InlineData("other", FiscalEnvironment.Production)]
    public async Task Without_a_real_provider_nothing_is_reported_as_validated(string provider, FiscalEnvironment environment)
    {
        var connection = Connection(null) with { Provider = provider, Environment = environment };

        (await Adapter.SubmitAsync(Payload(), connection, Ct)).Error.ShouldBe(ColombianFiscalAdapter.ProviderUnknown);
        (await Adapter.QueryStatusAsync(Payload().Track(null), connection, Ct)).Error.ShouldBe(ColombianFiscalAdapter.ProviderUnknown);
        (await Adapter.TestAsync(connection, Ct)).Error.ShouldBe(ColombianFiscalAdapter.ProviderUnknown);
    }

    [Fact]
    public void A_document_without_a_party_or_a_legal_type_is_not_built()
    {
        var document = Document();

        Adapter.Build(document).IsSuccess.ShouldBeTrue();
        Adapter.Build(document with { Party = null }).Error.ShouldBe(ColombianFiscalAdapter.Invalid);
        Adapter.Build(document with { LegalType = null }).Error.ShouldBe(ColombianFiscalAdapter.Invalid);
    }

    [Fact]
    public void A_connection_never_shows_its_credentials()
    {
        var connection = Connection("accept") with { Secrets = new Dictionary<string, string> { ["api_key"] = "valor-secreto" } };

        connection.ToString().ShouldNotContain("valor-secreto");
        connection.ToString().ShouldNotContain("api_key");
    }

    private static FiscalPayload Payload() =>
        new(Guid.Parse("019b0000-0000-7000-8000-00000000000a"), "sales.invoice", "application/json", new byte[] { 1 }, "x", "FV-1", IssuedAt);

    private static FiscalConnection Connection(string? scenario, string? minutes = null)
    {
        var settings = new Dictionary<string, string>();
        if (scenario is not null)
        {
            settings["scenario"] = scenario;
        }

        if (minutes is not null)
        {
            settings["outage_minutes"] = minutes;
        }

        return new FiscalConnection(Guid.NewGuid(), Guid.NewGuid(), "simulated", FiscalEnvironment.Simulated, settings, new Dictionary<string, string>());
    }

    private static FiscalDocument Document() => new(
        Guid.NewGuid(),
        new CompanyProfile(Guid.NewGuid(), "Empresa", "CO", "COP", new CompanyFiscalData("co_nit", "900100200", "1", "{}"), new ActivePackage("co", new SemanticVersion(0, 2, 0))),
        "sales.invoice",
        "01",
        "FV-1",
        new DateOnly(2026, 12, 23),
        IssuedAt,
        "issued",
        false,
        new FiscalParty(Guid.NewGuid(), "Cliente", "co_cc", "123", null, Array.Empty<string>().ToLookup(a => a)),
        "COP",
        1m,
        [],
        [],
        100m,
        19m,
        0m,
        0m,
        119m,
        119m,
        [],
        "{}");

    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}

using Erp.Localization.Abstractions.Parties;
using System.Text;
using Erp.BuildingBlocks.Accounting;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Application;
using Shouldly;

namespace Erp.UnitTests.Receivables;

public sealed class AccountingExportTests
{
    private static readonly Guid Company = Guid.CreateVersion7();
    private static readonly Guid Customer = Guid.CreateVersion7();
    private static readonly Guid Invoice = Guid.CreateVersion7();
    private static readonly DateOnly Day = new(2026, 3, 15);

    private static readonly AccountingMovement[] Movements =
    [
        AccountingMovement.Of(Day, "sales", "sales.invoice", Invoice, "FV-1", Customer, "receivables.customer", 119m, "COP", 119m, 1m),
        AccountingMovement.Of(Day, "sales", "sales.invoice", Invoice, "FV-1", Customer, "sales.revenue.general", -100m, "COP", -100m, 1m),
        AccountingMovement.Of(Day, "sales", "sales.invoice", Invoice, "FV-1", Customer, "sales.tax.t1", -19m, "COP", -19m, 1m),
    ];

    [Fact]
    public async Task The_layout_maps_each_category_to_the_most_specific_account_and_formats_the_columns()
    {
        var spec = new ExportSpec(
            ";",
            "dd/MM/yyyy",
            ",",
            true,
            [new("Fecha", "date"), new("Cuenta", "account"), new("Tercero", "party_identification"), new("Debito", "debit"), new("Credito", "credit"), new(null, "constant", "ERP")],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["receivables"] = "130505", ["sales.revenue"] = "413505", ["sales.tax"] = "240801" });

        var file = await Export().GenerateAsync(Company, Day, Day, spec, allowUnmapped: false, CancellationToken.None);

        file.IsSuccess.ShouldBeTrue();
        var lines = Encoding.UTF8.GetString(file.Value.Content).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines.ShouldBe(
        [
            "Fecha;Cuenta;Tercero;Debito;Credito;constant",
            "15/03/2026;130505;900123;119,00;0,00;ERP",
            "15/03/2026;413505;900123;0,00;100,00;ERP",
            "15/03/2026;240801;900123;0,00;19,00;ERP",
        ]);
        file.Value.Debits.ShouldBe(file.Value.Credits);
        file.Value.Unbalanced.ShouldBeEmpty();
    }

    [Fact]
    public async Task Categories_without_an_account_stop_the_export_unless_allowed()
    {
        var spec = ExportSpec.Default with
        {
            Accounts = new Dictionary<string, string>(StringComparer.Ordinal) { ["receivables"] = "130505" },
        };

        var refused = await Export().GenerateAsync(Company, Day, Day, spec, allowUnmapped: false, CancellationToken.None);
        refused.Error.Code.ShouldBe("receivables.export.unmapped_categories");

        var allowed = await Export().GenerateAsync(Company, Day, Day, spec, allowUnmapped: true, CancellationToken.None);
        allowed.IsSuccess.ShouldBeTrue();
        allowed.Value.Movements.ShouldBe(3);
    }

    [Fact]
    public async Task A_range_longer_than_a_year_or_reversed_is_rejected()
    {
        (await Export().GenerateAsync(Company, Day, Day.AddDays(400), ExportSpec.Default, false, CancellationToken.None))
            .Error.Code.ShouldBe("receivables.export.range_too_long");
        (await Export().GenerateAsync(Company, Day, Day.AddDays(-1), ExportSpec.Default, false, CancellationToken.None))
            .Error.Code.ShouldBe("receivables.date_range_invalid");
    }

    [Fact]
    public void An_unknown_field_is_rejected() =>
        AccountingExport.Validate(ExportSpec.Default with { Columns = [new(null, "salary")] }).Error.Code.ShouldBe("receivables.export.field_unknown");

    private static AccountingExport Export() => new([new FixedSource()], new Names());

    private sealed class FixedSource : IAccountingMovementSource
    {
        public string Source => "sales";

        public Task<IReadOnlyList<AccountingMovement>> ListAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccountingMovement>>([.. Movements.Where(m => m.Date >= from && m.Date <= to)]);
    }

    private sealed class Names : IPartiesApi
    {
        public Task<IReadOnlyDictionary<Guid, PartyName>> GetNamesAsync(IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, PartyName>>(
                new Dictionary<Guid, PartyName> { [Customer] = new(Customer, "Cliente", new PartyIdentification("company", "900123", null)) });

        public Task<PartySummary?> FindAsync(Guid partyId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<PartyTaxAttributeValue>> GetTaxAttributesAsync(Guid partyId, DateOnly date, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<PartyTaxAttributeValue>>> ListTaxAttributesAsync(
            IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PartyCredit?> GetCreditAsync(Guid partyId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Guid?> GetPriceListIdAsync(Guid partyId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Guid?> GetSalespersonIdAsync(Guid partyId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int?> GetPaymentTermDaysAsync(Guid partyId, string role, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string?> FindDocumentEmailAsync(Guid partyId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string?> FindDocumentAddressAsync(Guid partyId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

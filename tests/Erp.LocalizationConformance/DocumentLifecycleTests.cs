using Erp.BuildingBlocks.Accounting;
using Erp.Documents.Fiscal;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Parties.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>
/// Cada tipo de documento del núcleo, en una empresa con cada paquete: se calcula, numera, emite, imprime, transmite, anula o
/// acredita y exporta.
/// </summary>
public sealed class DocumentLifecycleTests(ConformanceApi api)
{
    /// <summary>Tipos que siempre dejan asiento.</summary>
    private static readonly string[] Accounted =
        [
            "sales.invoice", "sales.pos_ticket", "sales.credit_note", "sales.debit_note",
            "purchasing.invoice", "purchasing.support_document", "purchasing.credit_note",
        ];

    public static TheoryData<string, string> Documents
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var package in GoldenFiles.Packages)
            {
                foreach (var type in DocumentFlows.Types)
                {
                    data.Add(package.Manifest.Code, type);
                }
            }

            return data;
        }
    }

    [Fact]
    public void Every_document_type_of_the_core_has_a_flow() =>
        api.Api.Services.GetRequiredService<DocumentTypeRegistry>().All.Select(t => t.Code)
            .ShouldBe([.. DocumentFlows.Types, .. DocumentFlows.TypesOfSomePackages], ignoreOrder: true, "Un tipo nuevo necesita su flujo en DocumentFlows.");

    [Theory]
    [MemberData(nameof(Documents))]
    public async Task Calculates_numbers_issues_prints_transmits_corrects_and_exports(string code, string type)
    {
        var company = await api.CompanyAsync(code);
        var issued = await new DocumentFlows(company).IssueAsync(type);

        await DocumentFlows.WithDocumentAsync(company, type, issued.Id, async (services, engine, document, ct) =>
        {
            var localization = services.GetRequiredService<ILocalizationExtensions>();
            document.Status.ShouldBe(DocumentStates.Issued);
            document.NumberText.ShouldNotBeNullOrEmpty();

            var again = (await engine.CalculateAsync(document, ct)).Value;
            (again.NetTotal, again.TaxTotal, again.WithholdingTotal, again.Total)
                .ShouldBe((document.NetTotal, document.TaxTotal, document.WithholdingTotal, document.Total), "Recalcular un emitido da lo mismo.");
            if (company.Profile.TaxCategory is not null && company.Package.Data.DocumentTypes.Any(d => d.DocumentType == type))
            {
                document.Taxes.ShouldNotBeEmpty("La categoría del perfil es gravada.");
            }

            var states = localization.Get<IDocumentStatePolicy>(company.Active).For(type);
            document.FiscalStatus.ShouldBe(
                states?.OnIssue is { } onIssue ? states.Transitions.Single(t => t.Code == onIssue).To : FiscalStateModel.Initial);

            foreach (var language in GoldenFiles.Languages)
            {
                (await services.GetRequiredService<DocumentHtmlRenderer>().RenderAsync(document, language, 2, ct)).ShouldContain(document.NumberText);
            }

            var adapter = localization.Get<IFiscalDocumentAdapter>(company.Active);
            adapter.Handles(type).ShouldBe(states is not null, "Un documento tiene estados fiscales si y solo si se transmite.");
            if (adapter.Handles(type))
            {
                await TransmitAsync(adapter, await FiscalAsync(services, company, document, ct), states!, ct);
            }

            return true;
        });

        // Lo anulado sale de la exportación: se comprueba antes y después de corregir.
        await ExportAsync(company, Accounted.Contains(type) ? issued : null);
        await issued.Correct();
        await ExportAsync(company, expected: null);
    }

    [Theory]
    [MemberData(nameof(GoldenFiles.PackageCodes), MemberType = typeof(GoldenFiles))]
    public async Task Once_the_authority_answers_the_package_decides_between_voiding_and_crediting(string code)
    {
        var company = await api.CompanyAsync(code);
        var issued = await new DocumentFlows(company).IssueAsync("sales.invoice");
        var decision = await DocumentFlows.WithDocumentAsync(company, issued.Type, issued.Id, async (services, engine, document, ct) =>
        {
            var localization = services.GetRequiredService<ILocalizationExtensions>();
            var adapter = localization.Get<IFiscalDocumentAdapter>(company.Active);
            if (adapter.Handles(document.DocumentType))
            {
                var payload = adapter.Build(await FiscalAsync(services, company, document, ct)).Value;
                var connection = SimulatedConnection(adapter, document.CompanyId);
                var answer = (await adapter.SubmitAsync(payload, connection, ct)).Value;
                if (answer.Outcome == FiscalOutcome.Pending)
                {
                    answer = (await adapter.QueryStatusAsync(payload.Track(answer.TrackingId), connection, ct)).Value;
                }

                answer.Outcome.ShouldBe(FiscalOutcome.Accepted, "El ambiente simulado acepta un documento correcto.");
                (await engine.TransitionAsync(document.Id, DocumentTrack.Fiscal, answer.Transition!, null, ct)).IsSuccess.ShouldBeTrue();
            }

            return await localization.Get<IAnnulmentPolicy>(company.Active).DecideAsync(document.ToAnnulmentRequest(company.Active), ct);
        });

        if (decision == AnnulmentDecision.Void)
        {
            await issued.Correct();
            return;
        }

        (await company.RefusedAsync("POST", $"/api/v1/sales/invoices/{issued.Id}/void", new { reason = "Conformidad" }))
            .ShouldBe("sales.invoice.credit_note_required");
        await new DocumentFlows(company).CreditAsync(issued);
    }

    [Theory]
    [MemberData(nameof(GoldenFiles.PackageCodes), MemberType = typeof(GoldenFiles))]
    public async Task Its_legal_reports_and_calendar_work_with_real_documents(string code)
    {
        var company = await api.CompanyAsync(code);
        var issued = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await DocumentFlows.WithDocumentAsync(company, issued.Type, issued.Id, async (services, _, document, ct) =>
        {
            var localization = services.GetRequiredService<ILocalizationExtensions>();
            var translations = services.GetRequiredService<Erp.BuildingBlocks.Translations.TranslationCatalog>();
            var profile = (await localization.FindCompanyAsync(company.Company, ct))!;
            var date = document.DocumentDate!.Value;
            // Un solo día: hay archivos que no admiten fechas de dos periodos.
            var input = new LegalReportInput(
                profile, date, date, [await FiscalAsync(services, company, document, ct)], await MovementsAsync(services, company, ct));
            var (from, to) = (new DateOnly(date.Year, 1, 1), new DateOnly(date.Year, 12, 31));
            foreach (var report in localization.GetAll<ILegalReport>(company.Active))
            {
                translations.Find("es-CO", "localization.reports." + report.Code).ShouldNotBeNull();
                var asked = report.Period == LegalReportPeriod.Year ? input with { From = from, To = to } : input;
                List<string?> formats = [.. report.GetFormats(profile, date.Year).Select(f => f.Code)];
                if (formats.Count == 0 && report.Period != LegalReportPeriod.Year)
                {
                    formats.Add(null);
                }

                // Un reporte anual puede no tener todavía los formatos de este año.
                foreach (var format in formats)
                {
                    var file = report.Generate(asked with { Format = format });
                    if (file.IsFailure && file.Error.Code == LegalReportErrors.Empty.Code)
                    {
                        // Un archivo de compras no tiene qué decir de una venta.
                        continue;
                    }

                    file.IsSuccess.ShouldBeTrue(file.IsFailure ? file.Error.Code : null);
                    file.Value.Content.Length.ShouldBePositive();
                    file.Value.Content.ToArray().ShouldBe(
                        report.Generate(asked with { Format = format }).Value.Content.ToArray(), "El mismo periodo da el mismo archivo.");
                }
            }

            var deadlines = localization.Get<IFiscalCalendar>(company.Active).GetDeadlines(profile, from, to);
            deadlines.ShouldAllBe(d => d.DueDate >= from && d.DueDate <= to && d.PeriodStart <= d.PeriodEnd);
            deadlines.Select(d => d.Code).Distinct().Where(c => translations.Find("es-CO", "localization.obligations." + c) is null).ShouldBeEmpty();
            return true;
        });
    }

    private static async Task TransmitAsync(IFiscalDocumentAdapter adapter, FiscalDocument document, FiscalStateModel states, CancellationToken ct)
    {
        document.LegalType.ShouldNotBeNull("Falta el tipo en document-types.json.");
        var built = adapter.Build(document);
        built.IsSuccess.ShouldBeTrue(built.IsFailure ? built.Error.Code : null);
        (built.Value.DocumentId, built.Value.Content.IsEmpty).ShouldBe((document.Id, false));
        adapter.Build(document).Value.Content.ToArray().ShouldBe(built.Value.Content.ToArray(), "La cola reintenta: armarlo de nuevo da lo mismo.");

        var connection = SimulatedConnection(adapter, document.Company.Id);
        (await adapter.TestAsync(connection, ct)).IsSuccess.ShouldBeTrue();
        var submitted = (await adapter.SubmitAsync(built.Value, connection, ct)).Value;
        (await adapter.SubmitAsync(built.Value, connection, ct)).Value.TrackingId.ShouldBe(submitted.TrackingId);
        FiscalResponse[] answers =
        [
            submitted,
            (await adapter.HandleContingencyAsync(built.Value, connection, ct)).Value,
            (await adapter.QueryStatusAsync(built.Value.Track(submitted.TrackingId), connection, ct)).Value,
        ];

        answers.Select(a => a.Transition).OfType<string>().Except(states.Transitions.Select(t => t.Code))
            .ShouldBeEmpty("El adaptador pide transiciones que el paquete no declara.");
    }

    /// <summary>Un paquete que transmite trae un proveedor simulado que funciona sin configurar nada.</summary>
    private static FiscalConnection SimulatedConnection(IFiscalDocumentAdapter adapter, Guid companyId)
    {
        adapter.Providers.Select(p => p.Code).ShouldBeUnique();
        var provider = adapter.Providers.First(p => p.Environments.Contains(FiscalEnvironment.Simulated));
        provider.Fields.ShouldAllBe(f => !f.Required);
        return new FiscalConnection(
            Guid.CreateVersion7(), companyId, provider.Code, FiscalEnvironment.Simulated, new Dictionary<string, string>(), new Dictionary<string, string>());
    }

    private static async Task ExportAsync(ConformanceCompany company, IssuedDocument? expected)
    {
        var movements = await company.InScopeAsync((services, ct) => MovementsAsync(services, company, ct));
        foreach (var entry in movements.GroupBy(m => (m.Source, m.DocumentId)))
        {
            entry.Sum(m => m.Debit).ShouldBe(entry.Sum(m => m.Credit), $"Asiento descuadrado: {entry.First().DocumentType} {entry.First().Number}");
        }

        var period = $"from={company.Stock.Today.AddDays(-1):yyyy-MM-dd}&to={company.Stock.Today.AddDays(1):yyyy-MM-dd}";
        using var response = await company.Client.GetAsync(
            $"/api/v1/receivables/accounting/export?companyId={company.Company}&{period}", TestContext.Current.CancellationToken);
        var file = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue(file);
        if (expected is not null)
        {
            file.ShouldContain(expected.Body.GetProperty("header").GetProperty("number").GetString()!);
        }
    }

    private static async Task<IReadOnlyList<AccountingMovement>> MovementsAsync(IServiceProvider services, ConformanceCompany company, CancellationToken ct)
    {
        var movements = new List<AccountingMovement>();
        foreach (var source in services.GetServices<IAccountingMovementSource>())
        {
            movements.AddRange(await source.ListAsync(company.Company, company.Stock.Today.AddDays(-1), company.Stock.Today.AddDays(1), ct));
        }

        return movements;
    }

    private static async Task<FiscalDocument> FiscalAsync(IServiceProvider services, ConformanceCompany company, Document document, CancellationToken ct)
    {
        var profile = (await services.GetRequiredService<ILocalizationExtensions>().FindCompanyAsync(document.CompanyId, ct))!;
        var parties = services.GetRequiredService<IPartiesApi>();
        var party = (await parties.FindAsync(document.PartyId!.Value, ct))!;
        var attributes = await parties.GetTaxAttributesAsync(party.Id, document.DocumentDate!.Value, ct);
        return document.ToFiscalDocument(
            profile,
            company.Package.Data,
            new FiscalParty(
                party.Id, party.DisplayName, party.Identification.Type, party.Identification.Number, party.Identification.CheckDigit,
                attributes.ToLookup(a => a.Key, a => a.Value)),
            []);
    }
}

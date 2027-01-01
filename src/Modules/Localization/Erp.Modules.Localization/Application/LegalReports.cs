using Erp.BuildingBlocks.Accounting;
using Erp.Documents.Fiscal;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Parties.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Application;

/// <summary>Reporte legal disponible para una empresa y sus formatos en un año.</summary>
internal sealed record AvailableReport(string Code, LegalReportPeriod Period, IReadOnlyList<LegalReportFormat> Formats);

/// <summary>Qué se pide de un reporte: el año si es anual; si no, dos fechas.</summary>
internal sealed record LegalReportRequest(int? Year, DateOnly? From, DateOnly? To, string? Format);

/// <summary>
/// Reportes legales que trae el paquete de cada empresa: reúne los documentos del periodo y se los da al reporte, que solo arma el
/// archivo. No comprueba permisos.
/// </summary>
internal sealed class LegalReports(
    ILocalizationExtensions extensions, LocalizationRegistry registry, IssuedDocuments documents,
    IEnumerable<IAccountingMovementSource> movements, IEnumerable<IFiscalDocumentDetailSource> details,
    IEnumerable<IFiscalCertificateSource> certificates, IPartiesApi parties, IFiscalStore store)
{
    private const int MaxDays = 366;
    private const int FirstYear = 2000;
    private const int LastYear = 2100;

    public async Task<Result<IReadOnlyList<AvailableReport>>> ListAsync(Guid companyId, int year, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(companyId, cancellationToken) is not { } company)
        {
            return Result.Failure<IReadOnlyList<AvailableReport>>(FiscalErrors.CompanyNotFound);
        }

        return Result.Success<IReadOnlyList<AvailableReport>>(
        [
            .. extensions.GetAll<ILegalReport>(company.Package).Select(r => new AvailableReport(r.Code, r.Period, r.GetFormats(company, year))),
        ]);
    }

    public async Task<Result<LegalReportFile>> GenerateAsync(
        Guid companyId, string code, LegalReportRequest request, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(companyId, cancellationToken) is not { } company)
        {
            return Result.Failure<LegalReportFile>(FiscalErrors.CompanyNotFound);
        }

        if (extensions.GetAll<ILegalReport>(company.Package).FirstOrDefault(r => r.Code == code) is not { } report)
        {
            return Result.Failure<LegalReportFile>(ComplianceErrors.ReportNotFound);
        }

        var period = PeriodOf(report, request);
        if (period.IsFailure)
        {
            return Result.Failure<LegalReportFile>(period.Error);
        }

        var (from, to) = period.Value;
        var formats = report.GetFormats(company, to.Year);
        var format = formats.FirstOrDefault(f => f.Code == request.Format) ?? (formats.Count == 1 && request.Format is null ? formats[0] : null);
        var input = new LegalReportInput(company, from, to, [], [], request.Format);
        if (formats.Count > 0 && format is null)
        {
            // El reporte sabe decir qué falta; no hace falta leer un año de documentos para eso.
            return report.Generate(input);
        }

        var found = await ReadAsync(company, format?.DocumentTypes, from, to, cancellationToken);
        return report.Generate(input with
        {
            Documents = report.UsesDetails ? await WithDetailsAsync(found, cancellationToken) : found,
            Certificates = report.UsesCertificates ? await ReadCertificatesAsync(companyId, from, to, cancellationToken) : [],
            Movements = report.UsesMovements ? await ReadMovementsAsync(companyId, from, to, cancellationToken) : [],
        });
    }

    private static Result<(DateOnly From, DateOnly To)> PeriodOf(ILegalReport report, LegalReportRequest request)
    {
        if (report.Period == LegalReportPeriod.Year)
        {
            return request.Year is { } year and >= FirstYear and <= LastYear
                ? Result.Success((new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)))
                : Result.Failure<(DateOnly, DateOnly)>(ComplianceErrors.PeriodInvalid);
        }

        if (request is not { From: { Year: >= FirstYear } from, To: { Year: <= LastYear } to } || from > to)
        {
            return Result.Failure<(DateOnly, DateOnly)>(ComplianceErrors.PeriodInvalid);
        }

        return to.DayNumber - from.DayNumber < MaxDays
            ? Result.Success((from, to))
            : Result.Failure<(DateOnly, DateOnly)>(ComplianceErrors.PeriodTooLong);
    }

    private async Task<IReadOnlyList<FiscalDocument>> ReadAsync(
        CompanyProfile company, IReadOnlyList<string>? types, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var data = registry.DataOf(company);
        var found = new List<FiscalDocument>();
        var partyIds = new HashSet<Guid>();
        await foreach (var document in documents.ListAsync(company.Id, types, from, to, cancellationToken))
        {
            // Los terceros se leen juntos al final; mientras tanto va solo su identificador.
            var party = document.PartyId is { } id ? new FiscalParty(id, string.Empty, string.Empty, string.Empty, null, NoAttributes) : null;
            found.Add(document.ToFiscalDocument(company, data, party, []));
            if (party is not null)
            {
                partyIds.Add(party.Id);
            }
        }

        var names = await parties.GetNamesAsync(partyIds, cancellationToken);
        var attributes = await parties.ListTaxAttributesAsync(partyIds, cancellationToken);
        return [.. found.Select(d => d.Party is { } party ? d with { Party = PartyOf(party.Id, d.Date, names, attributes) } : d)];
    }

    private async Task<IReadOnlyList<FiscalDocument>> WithDetailsAsync(IReadOnlyList<FiscalDocument> found, CancellationToken cancellationToken)
    {
        var ids = found.Select(d => d.Id).ToList();
        var known = new Dictionary<Guid, FiscalDocumentDetails>();
        foreach (var source in details)
        {
            foreach (var (id, detail) in await source.FindAsync(ids, cancellationToken))
            {
                known[id] = detail;
            }
        }

        var transmitted = found.Where(d => d.FiscalStatus != DocumentStates.FiscalNone).Select(d => d.Id).ToList();
        var controls = await store.FindControlNumbersAsync(transmitted, cancellationToken);
        return [.. found
            .Select(d => controls.TryGetValue(d.Id, out var control) ? d with { ControlNumber = control } : d)
            .Select(d => known.TryGetValue(d.Id, out var detail)
                ? d with { External = detail.External, References = detail.Corrected is { } corrected ? [corrected] : [] }
                : d)];
    }

    private async Task<IReadOnlyList<FiscalCertificate>> ReadCertificatesAsync(
        Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var found = new List<FiscalCertificate>();
        foreach (var source in certificates)
        {
            found.AddRange(await source.ListAsync(companyId, from, to, cancellationToken));
        }

        var partyIds = found.Select(c => c.PartyId).ToHashSet();
        var names = await parties.GetNamesAsync(partyIds, cancellationToken);
        var attributes = await parties.ListTaxAttributesAsync(partyIds, cancellationToken);
        return [.. found.Select(c => c with { Party = PartyOf(c.PartyId, c.Date, names, attributes) })];
    }

    private static readonly ILookup<string, string> NoAttributes = Array.Empty<string>().ToLookup(a => a, StringComparer.Ordinal);

    /// <summary>Con los atributos que regían en la fecha del documento.</summary>
    private static FiscalParty? PartyOf(
        Guid id, DateOnly date, IReadOnlyDictionary<Guid, PartyName> names,
        IReadOnlyDictionary<Guid, IReadOnlyList<PartyTaxAttributeValue>> attributes) =>
        names.TryGetValue(id, out var party)
            ? new FiscalParty(
                id,
                party.DisplayName,
                party.Identification.Type,
                party.Identification.Number,
                party.Identification.CheckDigit,
                attributes.GetValueOrDefault(id, []).Where(a => a.ValidFrom <= date && (a.ValidTo is null || date <= a.ValidTo))
                    .ToLookup(a => a.Key, a => a.Value, StringComparer.Ordinal))
            : null;

    private async Task<IReadOnlyList<AccountingMovement>> ReadMovementsAsync(
        Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var found = new List<AccountingMovement>();
        foreach (var source in movements.OrderBy(m => m.Source, StringComparer.Ordinal))
        {
            found.AddRange(await source.ListAsync(companyId, from, to, cancellationToken));
        }

        return found;
    }
}

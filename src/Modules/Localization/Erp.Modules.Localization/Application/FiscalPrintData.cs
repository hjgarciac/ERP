using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Parties.Contracts;

namespace Erp.Modules.Localization.Application;

/// <summary>Agrega al PDF quién emite el documento, a quién y lo que dijo el organismo fiscal.</summary>
internal sealed class FiscalPrintData(ILocalizationExtensions extensions, IPartiesApi parties, IFiscalStore store) : IDocumentPrintDataSource
{
    public async Task AddAsync(Document document, IDictionary<string, object?> model, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(document.CompanyId, cancellationToken) is { } company)
        {
            model["company"] = Identified(company.LegalName, company.Fiscal.TaxId, company.Fiscal.TaxIdCheckDigit);
        }

        if (document.PartyId is { } partyId && await parties.FindAsync(partyId, cancellationToken) is { } party)
        {
            var identified = Identified(party.DisplayName, party.Identification.Number, party.Identification.CheckDigit);
            identified["id_type"] = "parties.id_types." + party.Identification.Type;
            model["party"] = identified;
        }

        if (document.FiscalStatus != DocumentStates.FiscalNone)
        {
            (await ReadAsync(document, cancellationToken)).AddTo(model);
        }
    }

    private async Task<FiscalPrint> ReadAsync(Document document, CancellationToken cancellationToken)
    {
        var submission = await store.FindLatestAsync(document.Id, cancellationToken);

        // Recién emitido puede no haberse enviado: irá por la conexión activa.
        var connection = submission?.ConnectionId is { } used
            ? await store.FindConnectionAsync(used, cancellationToken)
            : await store.FindActiveConnectionAsync(document.CompanyId, cancellationToken);
        var simulated = connection?.Environment == FiscalEnvironment.Simulated;
        return submission is { Status: FiscalSubmissionStates.Accepted }
            ? new FiscalPrint(simulated, submission.UniqueCode, submission.QrContent)
            {
                ControlNumber = submission.ControlNumber,
                Details = submission.ReadReceiptDetails(),
            }
            : new FiscalPrint(simulated, null, null);
    }

    private static Dictionary<string, object?> Identified(string name, string? taxId, string? checkDigit) => new()
    {
        ["name"] = name,
        ["tax_id"] = taxId is null || checkDigit is null ? taxId : $"{taxId}-{checkDigit}",
    };
}

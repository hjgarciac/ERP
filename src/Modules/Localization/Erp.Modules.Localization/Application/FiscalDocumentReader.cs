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

/// <summary>Arma la copia de un documento emitido que ve el adaptador: con su tercero en la fecha del documento y lo que corrige.</summary>
internal sealed class FiscalDocumentReader(
    IssuedDocuments documents, IFiscalStore store, LocalizationRegistry registry, IPartiesApi parties)
{
    /// <summary>Reúne lo que el adaptador del país necesita para comunicar el documento.</summary>
    /// <param name="environment">En el que se va a transmitir.</param>
    /// <returns>
    /// <see cref="FiscalErrors.ReferencePending"/> si corrige un documento que el organismo aún no aceptó: recibiría una nota de algo
    /// que no conoce. <see cref="FiscalErrors.ReferenceOtherEnvironment"/> si lo aceptó en otro ambiente: tampoco lo conoce.
    /// </returns>
    public async Task<Result<FiscalDocument>> ReadAsync(
        string source, Document document, CompanyProfile company, FiscalEnvironment environment, CancellationToken cancellationToken)
    {
        var references = new List<FiscalReference>();
        if (await documents.FindCorrectedAsync(source, document.Id, cancellationToken) is { } corrected)
        {
            if (corrected.FiscalStatus != DocumentStates.FiscalNone)
            {
                if (await store.FindLatestAsync(corrected.Id, cancellationToken) is not
                    { Status: FiscalSubmissionStates.Accepted, ConnectionId: { } acceptedWith })
                {
                    return Result.Failure<FiscalDocument>(FiscalErrors.ReferencePending);
                }

                if ((await store.FindConnectionAsync(acceptedWith, cancellationToken))?.Environment != environment)
                {
                    return Result.Failure<FiscalDocument>(FiscalErrors.ReferenceOtherEnvironment);
                }
            }

            references.Add(new FiscalReference(corrected.Id, corrected.DocumentType, corrected.NumberText, corrected.DocumentDate));
        }

        var package = company.Package ?? throw new InvalidOperationException("Sin paquete no hay documentos electrónicos.");
        var data = registry.Find(package.Code)!.DataAt(package.Version);
        return Result.Success(document.ToFiscalDocument(company, data, await ReadPartyAsync(document, cancellationToken), references));
    }

    private async Task<FiscalParty?> ReadPartyAsync(Document document, CancellationToken cancellationToken)
    {
        if (document.PartyId is not { } partyId || document.DocumentDate is not { } date ||
            await parties.FindAsync(partyId, cancellationToken) is not { } party)
        {
            return null;
        }

        var attributes = await parties.GetTaxAttributesAsync(partyId, date, cancellationToken);
        return new FiscalParty(
            party.Id,
            party.DisplayName,
            party.Identification.Type,
            party.Identification.Number,
            party.Identification.CheckDigit,
            attributes.ToLookup(a => a.Key, a => a.Value, StringComparer.Ordinal));
    }
}

using Erp.Documents.Fiscal;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Parties.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Application;

/// <summary>Arma la copia de un documento emitido que ve el adaptador: con su tercero en la fecha del documento y lo que corrige.</summary>
internal sealed class FiscalDocumentReader(
    IssuedDocuments documents, IFiscalStore store, LocalizationRegistry registry, IPartiesApi parties, ICatalogProductsApi products)
{
    /// <summary>Reúne lo que el adaptador del país necesita para comunicar el documento.</summary>
    /// <param name="environment">En el que se va a transmitir.</param>
    /// <param name="withDetails">Lo que dice <see cref="IFiscalDocumentAdapter.UsesDetails"/>.</param>
    /// <returns>
    /// <see cref="FiscalErrors.ReferencePending"/> si corrige un documento que el organismo aún no aceptó: recibiría una nota de algo
    /// que no conoce. <see cref="FiscalErrors.ReferenceOtherEnvironment"/> si lo aceptó en otro ambiente: tampoco lo conoce.
    /// </returns>
    public async Task<Result<FiscalDocument>> ReadAsync(
        string source, Document document, CompanyProfile company, FiscalEnvironment environment, bool withDetails,
        CancellationToken cancellationToken)
    {
        var references = new List<FiscalReference>();
        if (await documents.FindCorrectedAsync(source, document.Id, cancellationToken) is { } corrected)
        {
            string? controlNumber = null;
            if (corrected.FiscalStatus != DocumentStates.FiscalNone)
            {
                if (await store.FindLatestAsync(corrected.Id, cancellationToken) is not
                    { Status: FiscalSubmissionStates.Accepted, ConnectionId: { } acceptedWith } accepted)
                {
                    return Result.Failure<FiscalDocument>(FiscalErrors.ReferencePending);
                }

                if ((await store.FindConnectionAsync(acceptedWith, cancellationToken))?.Environment != environment)
                {
                    return Result.Failure<FiscalDocument>(FiscalErrors.ReferenceOtherEnvironment);
                }

                controlNumber = accepted.ControlNumber;
            }

            references.Add(new FiscalReference(corrected.Id, corrected.DocumentType, corrected.NumberText, corrected.DocumentDate)
            {
                ControlNumber = controlNumber,
                Total = withDetails ? corrected.Total : null,
                Currency = withDetails ? corrected.CurrencyCode : null,
            });
        }

        var package = company.Package ?? throw new InvalidOperationException("Sin paquete no hay documentos electrónicos.");
        var data = registry.Find(package.Code)!.DataAt(package.Version);
        var copy = document.ToFiscalDocument(company, data, await ReadPartyAsync(document, cancellationToken), references);
        return Result.Success(withDetails ? await WithDetailsAsync(copy, cancellationToken) : copy);
    }

    private async Task<FiscalDocument> WithDetailsAsync(FiscalDocument document, CancellationToken cancellationToken)
    {
        var known = await products.FindManyAsync([.. document.Lines.Select(l => l.ProductId).OfType<Guid>().Distinct()], cancellationToken);
        return document with
        {
            Lines = [.. document.Lines.Select(l => l.ProductId is { } id && known.TryGetValue(id, out var product) ? l with { Code = product.Sku } : l)],
            Party = document.Party is not { } party ? null : party with
            {
                Address = await parties.FindDocumentAddressAsync(party.Id, cancellationToken),
                Email = await parties.FindDocumentEmailAsync(party.Id, cancellationToken),
            },
        };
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

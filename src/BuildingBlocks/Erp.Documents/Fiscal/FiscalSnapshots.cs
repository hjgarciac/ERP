using Erp.Documents.Model;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;

namespace Erp.Documents.Fiscal;

/// <summary>Lo que un paquete de país ve de un documento: copias inmutables, nunca el documento.</summary>
public static class FiscalSnapshots
{
    public static AnnulmentRequest ToAnnulmentRequest(this Document document, ActivePackage? package)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new AnnulmentRequest(
            package, document.CompanyId, document.Id, document.DocumentType, document.FiscalStatus, document.DocumentDate, document.IssuedAt);
    }

    /// <summary>Copia de un documento emitido para un adaptador fiscal o un reporte legal.</summary>
    /// <param name="document">Documento emitido, con sus líneas e impuestos.</param>
    /// <param name="company">Empresa que lo emitió.</param>
    /// <param name="data">Datos del paquete en la versión activa: de ellos sale el código legal vigente en la fecha.</param>
    /// <param name="party">Tercero, con sus atributos en la fecha del documento.</param>
    /// <param name="references">Documentos que corrige.</param>
    public static FiscalDocument ToFiscalDocument(
        this Document document, CompanyProfile company, PackageData data, FiscalParty? party, IReadOnlyList<FiscalReference> references)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(data);
        if (document.IssuedAt is not { } issuedAt || document.DocumentDate is not { } date)
        {
            throw new InvalidOperationException("Un borrador no tiene representación fiscal.");
        }

        var legal = data.DocumentTypes.FirstOrDefault(t =>
            t.DocumentType == document.DocumentType && t.ValidFrom <= date && (t.ValidTo is null || date <= t.ValidTo));
        return new FiscalDocument(
            document.Id,
            company,
            document.DocumentType,
            legal?.Code,
            document.NumberText,
            date,
            issuedAt,
            document.FiscalStatus,
            document.IsVoided,
            party,
            document.CurrencyCode,
            document.ExchangeRate,
            [
                .. document.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.LineNumber).Select(l => new FiscalLine(
                    l.LineNumber,
                    l.Description,
                    l.Quantity,
                    l.Unit,
                    l.UnitPrice,
                    l.DiscountTotal,
                    l.NetAmount,
                    l.Total,
                    l.TaxCategory,
                    l.WithholdingCategory,
                    [.. l.Taxes.Select(t => new FiscalTax(t.TaxCode, t.Rate, t.TaxBase, t.Amount, t.IsWithholding))]) { ProductId = l.ProductId }),
            ],
            [.. document.Taxes.Select(t => new FiscalTax(t.TaxCode, t.Rate, t.TaxBase, t.Amount, t.IsWithholding))],
            document.NetTotal,
            document.TaxTotal,
            document.WithholdingTotal,
            document.RoundingAdjustment,
            document.Total,
            document.PayableTotal,
            references,
            document.Ext);
    }
}

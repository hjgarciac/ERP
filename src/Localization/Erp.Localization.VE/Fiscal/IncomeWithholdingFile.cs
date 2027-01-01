using System.Text;
using System.Xml;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;
using static Erp.Localization.VE.Fiscal.VenezuelanFile;

namespace Erp.Localization.VE.Fiscal;

/// <summary>
/// Relación mensual en XML de los pagos sujetos a retención de ISLR. Sale de las compras registradas en el mes y trae también las que no
/// tuvieron retención, con 0 %: el portal calcula lo retenido y aplica el sustraendo.
/// </summary>
// TODO-LEGAL: armado con guías de terceros sobre el manual técnico 3.1; falta cargarlo en la prueba del portal (docs/localization/VE-pendientes.md).
internal sealed class IncomeWithholdingFile : ILegalReport
{
    private const int MaxNumber = 10;
    private const string PersonAttribute = "ve.income_person";
    private const string NaturalResident = "natural_resident";
    private const string LegalDomiciled = "legal_domiciled";

    private static readonly LegalReportFormat[] Formats = [new("xml", null, 1, [Purchase, SupportDocument, PurchaseCreditNote])];

    /// <summary>Código de cada concepto según quién cobra.</summary>
    // TODO-LEGAL: sin confirmar. Faltan los de no residentes y no domiciliados: sus compras impiden generar el archivo.
    private static readonly Dictionary<(string Concept, string Person), string> Concepts = new()
    {
        [("ve.fees", NaturalResident)] = "002",
        [("ve.fees", LegalDomiciled)] = "004",
        [("ve.commissions", NaturalResident)] = "018",
        [("ve.commissions", LegalDomiciled)] = "020",
        [("ve.services", NaturalResident)] = "053",
        [("ve.services", LegalDomiciled)] = "055",
        [("ve.rent", NaturalResident)] = "057",
        [("ve.rent", LegalDomiciled)] = "059",
        [("ve.freight", NaturalResident)] = "071",
        [("ve.freight", LegalDomiciled)] = "072",
        [("ve.advertising", NaturalResident)] = "083",
        [("ve.advertising", LegalDomiciled)] = "084",
    };

    public string Code => "ve.income_withholdings";

    public bool UsesMovements => false;

    public bool UsesDetails => true;

    public IReadOnlyList<LegalReportFormat> GetFormats(CompanyProfile company, int year) => Formats;

    public Result<LegalReportFile> Generate(LegalReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if ((input.From.Year, input.From.Month) != (input.To.Year, input.To.Month))
        {
            return Result.Failure<LegalReportFile>(LegalReportErrors.PeriodMismatch);
        }

        if (input.Company.Rif() is not { } agent)
        {
            return Result.Failure<LegalReportFile>(LegalReportErrors.CompanyIdRequired);
        }

        var documents = input.Documents.Where(d => !d.IsVoided && d.Date >= input.From && d.Date <= input.To).ToList();

        // Una nota de crédito no es un pago: resta de su factura si es del mismo mes. Si no, va en una declaración complementaria.
        var credits = documents.Where(d => d.DocumentType == PurchaseCreditNote && d.References.Count > 0)
            .SelectMany(d => Payments(d).Select(p => (d.References[0].DocumentId, p.Concept, p.Amount)))
            .ToLookup(c => (c.DocumentId, c.Concept), c => c.Amount);
        var details = new List<string[]>();
        foreach (var document in documents.Where(d => d.DocumentType is Purchase or SupportDocument).OrderBy(d => d.Date).ThenBy(d => d.Id))
        {
            foreach (var payment in Payments(document))
            {
                var amount = payment.Amount - credits[(document.Id, payment.Concept)].Sum();
                if (amount <= 0)
                {
                    continue;
                }

                if (document.Party.Rif() is not { } rif)
                {
                    return Unmapped("RifRetenido", document.Party?.IdNumber, document.Number);
                }

                var person = document.Party!.TaxAttributes[PersonAttribute].FirstOrDefault() ?? string.Empty;
                if (!Concepts.TryGetValue((payment.Concept, person), out var concept))
                {
                    return Unmapped("CodigoConcepto", $"{payment.Concept} {person}".Trim(), document.Number);
                }

                details.Add(
                [
                    rif, Clean(document.External?.Number, "0"), Clean(document.External?.ControlNumber, "NA"), Date(document.Date, "dd/MM/yyyy"), concept,
                    Number(amount), Number(payment.Rate),
                ]);
            }
        }

        return details.Count == 0
            ? Result.Failure<LegalReportFile>(LegalReportErrors.Empty)
            : Result.Success(new LegalReportFile(FileName(Code, input, "xml"), "application/xml", Write(agent, Date(input.To, "yyyyMM"), details)));
    }

    /// <summary>Lo pagado por cada concepto, en bolívares y sin IVA.</summary>
    private static IEnumerable<(string Concept, decimal Rate, decimal Amount)> Payments(FiscalDocument document) =>
        document.Lines.Where(l => l.WithholdingCategory is not null)
            .Select(l => (Line: l, Withheld: l.Taxes.FirstOrDefault(t => t.Withholding && t.Code == IncomeWithholding)))
            .GroupBy(l => l.Line.WithholdingCategory!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, g.Max(l => l.Withheld?.Rate ?? 0), VatFigures.Round(g.Sum(l => l.Withheld?.Base ?? l.Line.Net) * document.ExchangeRate)));

    /// <summary>Solo letras y cifras; <paramref name="missing"/> si no hay.</summary>
    private static string Clean(string? text, string missing)
    {
        var clean = string.Concat((text ?? string.Empty).Where(char.IsAsciiLetterOrDigit));
        return clean.Length == 0 ? missing : Last(clean, MaxNumber);
    }

    private static byte[] Write(string agent, string period, IEnumerable<string[]> details)
    {
        // El portal exige estas etiquetas en este orden.
        string[] tags = ["RifRetenido", "NumeroFactura", "NumeroControl", "FechaOperacion", "CodigoConcepto", "MontoOperacion", "PorcentajeRetencion"];
        using var content = new MemoryStream();
        using (var xml = XmlWriter.Create(content, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, NewLineChars = "\r\n" }))
        {
            xml.WriteStartElement("RelacionRetencionesISLR");
            xml.WriteAttributeString("RifAgente", agent);
            xml.WriteAttributeString("Periodo", period);
            foreach (var detail in details)
            {
                xml.WriteStartElement("DetalleRetencion");
                foreach (var (tag, value) in tags.Zip(detail))
                {
                    xml.WriteElementString(tag, value);
                }

                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        return content.ToArray();
    }
}

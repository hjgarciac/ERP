using System.Text;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.SharedKernel.Results;
using static Erp.Localization.VE.Fiscal.VenezuelanFile;

namespace Erp.Localization.VE.Fiscal;

/// <summary>
/// Archivo de las retenciones de IVA de una quincena: 16 columnas separadas por tabulador, sin títulos. Sale de los comprobantes emitidos en
/// esos días, con una línea por documento y alícuota.
/// </summary>
// TODO-LEGAL: armado con guías de terceros sobre el instructivo 2.5; falta cargarlo en la prueba del portal (docs/localization/VE-pendientes.md).
internal sealed class VatWithholdingFile(LocalizationRegistry registry) : ILegalReport
{
    private const string NoValue = "0";
    private const int MaxNumber = 20;
    private const int CertificateDigits = 14;
    private const int LastDayOfFirstHalf = 15;
    private const string Invoice = "01";

    private static readonly LegalReportFormat[] Formats = [new("txt", null, 1, [])];

    public string Code => "ve.vat_withholdings";

    public bool UsesMovements => false;

    public bool UsesCertificates => true;

    public IReadOnlyList<LegalReportFormat> GetFormats(CompanyProfile company, int year) => Formats;

    public Result<LegalReportFile> Generate(LegalReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if ((input.From.Year, input.From.Month, input.From.Day <= LastDayOfFirstHalf) != (input.To.Year, input.To.Month, input.To.Day <= LastDayOfFirstHalf))
        {
            return Result.Failure<LegalReportFile>(LegalReportErrors.PeriodMismatch);
        }

        if (input.Company.Rif() is not { } agent)
        {
            return Result.Failure<LegalReportFile>(LegalReportErrors.CompanyIdRequired);
        }

        var text = new StringBuilder();
        var data = registry.DataOf(input.Company);
        foreach (var certificate in input.Certificates
                     .Where(c => c is { Side: FiscalCertificateSide.Issued, TaxCode: VatWithholding } && c.Date >= input.From && c.Date <= input.To)
                     .OrderBy(c => c.Number, StringComparer.Ordinal).ThenBy(c => c.Id))
        {
            if (certificate.Number is not { Length: CertificateDigits } number || !number.All(char.IsAsciiDigit))
            {
                return Unmapped("Número de comprobante", certificate.Number, certificate.Number);
            }

            foreach (var document in certificate.Lines.GroupBy(l => l.DocumentId))
            {
                var line = document.First();
                var type = data.DocumentTypes.FirstOrDefault(t =>
                    t.DocumentType == line.DocumentType && t.ValidFrom <= certificate.Date && (t.ValidTo is null || certificate.Date <= t.ValidTo));
                if (type is null)
                {
                    return Unmapped("Tipo de documento", line.DocumentType, line.Number);
                }

                var corrected = Clean(line.Corrected?.External?.Number ?? line.Corrected?.Number);
                if (type.Code != Invoice && corrected == NoValue)
                {
                    return Unmapped("Documento afectado", null, line.Number);
                }

                foreach (var (vat, exempt, withheld) in Split(line, document.Sum(l => l.Withheld)))
                {
                    text.AppendJoin(
                        '\t',
                        agent, Date(input.To, "yyyyMM"), Date(line.Date, "yyyy-MM-dd"), "C", type.Code, certificate.Party.Rif() ?? NoValue, Clean(line.Number),
                        Clean(line.ControlNumber), Number(vat.Base + vat.Amount + exempt), Number(vat.Base), Number(withheld),
                        type.Code == Invoice ? NoValue : corrected, number, Number(exempt), Number(vat.Rate), NoValue).Append("\r\n");
                }
            }
        }

        // No se sabe qué archivo acepta el portal sin operaciones: la declaración en cero se hace allí.
        return text.Length == 0
            ? Result.Failure<LegalReportFile>(LegalReportErrors.Empty)
            : Result.Success(new LegalReportFile(FileName(Code, input, "txt"), "text/plain", Encoding.ASCII.GetBytes(text.ToString())));
    }

    /// <summary>
    /// Lo retenido se reparte según el IVA de cada alícuota y lo exento va con la más alta: las líneas de un documento suman el documento. Todo en
    /// positivo, también en una nota de crédito: el portal la resta por su tipo.
    /// </summary>
    private static IEnumerable<(VatRow Vat, decimal Exempt, decimal Withheld)> Split(FiscalCertificateLine line, decimal withheld)
    {
        var sign = line.Net < 0 ? -1m : 1m;
        var figures = VatFigures.Of(line.Taxes, line.Net ?? 0, sign);
        var pending = withheld * sign;
        for (var i = 0; i < figures.Rows.Count; i++)
        {
            var vat = figures.Rows[i];
            var last = i == figures.Rows.Count - 1;
            var share = last ? pending : figures.Amount == 0 ? 0 : VatFigures.Round(withheld * sign * vat.Amount / figures.Amount);
            pending -= share;
            yield return (vat, last ? figures.Exempt : 0, share);
        }
    }

    /// <summary>Solo letras, cifras y separadores, sin espacios; <c>0</c> si no hay.</summary>
    private static string Clean(string? text)
    {
        var clean = string.Concat((text ?? string.Empty).Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/' or '.'));
        return clean.Length == 0 ? NoValue : Last(clean, MaxNumber);
    }
}

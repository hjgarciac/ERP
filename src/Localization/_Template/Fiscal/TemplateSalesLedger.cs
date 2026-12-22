using System.Globalization;
using System.Text;
using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;

namespace Erp.Localization.XX.Fiscal;

/// <summary>Libro de ventas de ejemplo, en CSV: un renglón por documento transmitido.</summary>
// TODO-LEGAL: columnas, orden y formato del libro oficial.
internal sealed class TemplateSalesLedger : ILegalReport
{
    public string Code => "xx.sales_ledger";

    public Result<LegalReportFile> Generate(LegalReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var csv = new StringBuilder("type,number,date,net,tax,total,voided\r\n");
        foreach (var document in input.Documents.Where(d => d.LegalType is not null)
                     .OrderBy(d => d.Date).ThenBy(d => d.LegalType, StringComparer.Ordinal).ThenBy(d => d.Number, StringComparer.Ordinal))
        {
            csv.Append(CultureInfo.InvariantCulture, $"{document.LegalType},{document.Number},{document.Date:yyyy-MM-dd},");
            csv.Append(CultureInfo.InvariantCulture, $"{document.NetTotal},{document.TaxTotal},{document.Total},{document.IsVoided}\r\n");
        }

        var name = string.Create(CultureInfo.InvariantCulture, $"sales-ledger-{input.From:yyyyMMdd}-{input.To:yyyyMMdd}.csv");
        return Result.Success(new LegalReportFile(name, "text/csv", Encoding.UTF8.GetBytes(csv.ToString())));
    }
}

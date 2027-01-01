using Erp.Localization.Abstractions.Fiscal;

namespace Erp.Localization.VE.Fiscal;

/// <summary>Lo gravado con una alícuota.</summary>
/// <param name="Rate">16 = 16 %. Un bien suntuario va con la suma de la general y la adicional.</param>
internal sealed record VatRow(decimal Rate, decimal Base, decimal Amount);

/// <summary>Importes de un documento separados por alícuota, en bolívares.</summary>
/// <param name="Exempt">Exento, exonerado o no sujeto: lo que no está en ninguna alícuota.</param>
/// <param name="Rows">Una por alícuota, de menor a mayor. La de 0 % es la exportación.</param>
internal sealed record VatFigures(decimal Exempt, IReadOnlyList<VatRow> Rows)
{
    public const string Vat = "iva";
    public const string AdditionalVat = "iva_adicional";

    public static readonly VatFigures None = new(0, []);

    public decimal Amount => Rows.Sum(r => r.Amount);

    /// <summary>La suma de las partes: así cada renglón cuadra aunque la conversión a bolívares deje un céntimo de diferencia.</summary>
    public decimal Total => Exempt + Rows.Sum(r => r.Base + r.Amount);

    /// <param name="taxes">Los del documento; los que no son IVA se ignoran.</param>
    /// <param name="net">Total sin impuestos.</param>
    /// <param name="factor">Lo que convierte a bolívares y da el signo: negativo en una nota de crédito.</param>
    public static VatFigures Of(IEnumerable<FiscalTax> taxes, decimal net, decimal factor)
    {
        var vat = taxes.Where(t => !t.Withholding && t.Code is Vat or AdditionalVat)
            .Select(t => (t.Code, Row: new VatRow(t.Rate, Round(t.Base * factor), Round(t.Amount * factor)))).ToList();
        var rows = vat.Where(t => t.Code == Vat).Select(t => t.Row).OrderBy(r => r.Rate).ToList();
        foreach (var extra in vat.Where(t => t.Code == AdditionalVat).Select(t => t.Row))
        {
            // La adicional va sobre una parte de lo gravado con la general, que es la más alta: esa parte pasa a la alícuota sumada.
            if (rows.Count == 0)
            {
                rows.Add(extra);
                continue;
            }

            var general = rows[^1];
            var share = extra.Base == general.Base ? general.Amount : Round(extra.Base * general.Rate / 100m);
            rows[^1] = general with { Base = general.Base - extra.Base, Amount = general.Amount - share };
            rows.Add(new VatRow(general.Rate + extra.Rate, extra.Base, share + extra.Amount));
        }

        rows.RemoveAll(r => r is { Base: 0, Amount: 0 });
        return new VatFigures(Round(net * factor) - rows.Sum(r => r.Base), rows);
    }

    public static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}

using Erp.Localization.Abstractions.Packages;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Datos que puede llevar una columna de un <see cref="ReportFormatSeed"/>.</summary>
public static class ReportFields
{
    public const string Constant = "constant";
    public const string Year = "year";
    public const string PeriodStart = "period_start";
    public const string PeriodEnd = "period_end";

    /// <summary>Tipo del núcleo.</summary>
    public const string DocumentType = "document_type";

    /// <summary>Código legal del documento; vacío si el paquete no lo declara.</summary>
    public const string LegalType = "legal_type";

    public const string Number = "number";
    public const string Date = "date";
    public const string Currency = "currency";

    /// <summary>Código legal del tipo de identificación del tercero.</summary>
    public const string PartyIdType = "party_id_type";

    public const string PartyIdNumber = "party_id_number";
    public const string PartyCheckDigit = "party_check_digit";
    public const string PartyName = "party_name";

    /// <summary>Seguido del código de un atributo fiscal del tercero.</summary>
    public const string PartyAttributePrefix = "party_attributes.";

    /// <summary>Categoría fiscal del producto. Solo por líneas.</summary>
    public const string TaxCategory = "tax_category";

    /// <summary>Concepto de retención del producto. Solo por líneas.</summary>
    public const string WithholdingCategory = "withholding_category";

    /// <summary>Código del impuesto. Solo por impuestos.</summary>
    public const string Tax = "tax";

    /// <summary>Tarifa. Solo por impuestos.</summary>
    public const string TaxRate = "tax_rate";

    /// <summary>Importe sin impuestos. Solo por líneas.</summary>
    public const string Net = "net";

    public const string TaxBase = "tax_base";
    public const string TaxAmount = "tax_amount";

    /// <summary>Cuántos documentos hay en la fila.</summary>
    public const string Documents = "documents";

    private static readonly string[] Common =
    [
        Constant, Year, PeriodStart, PeriodEnd, DocumentType, LegalType, Number, Date, Currency, PartyIdType, PartyIdNumber, PartyCheckDigit,
        PartyName, TaxBase, TaxAmount, Documents,
    ];

    public static IReadOnlyList<string> For(ReportSource source) => source == ReportSource.Taxes
        ? [.. Common, Tax, TaxRate]
        : [.. Common, TaxCategory, WithholdingCategory, Net];

    /// <summary>Se suma en vez de separar filas.</summary>
    public static bool IsMeasure(string field) => field is Net or TaxBase or TaxAmount or Documents;
}

using System.Globalization;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.VE.Parties;
using Erp.SharedKernel.Results;

namespace Erp.Localization.VE.Fiscal;

/// <summary>Lo común de los archivos para el portal del SENIAT.</summary>
internal static class VenezuelanFile
{
    public const string Purchase = "purchasing.invoice";
    public const string SupportDocument = "purchasing.support_document";
    public const string PurchaseCreditNote = "purchasing.credit_note";
    public const string Sale = "sales.invoice";
    public const string PosTicket = "sales.pos_ticket";
    public const string SaleCreditNote = "sales.credit_note";
    public const string SaleDebitNote = "sales.debit_note";

    public const string VatWithholding = "ret_iva";
    public const string IncomeWithholding = "ret_islr";

    /// <summary>Letra y nueve cifras, con el dígito de verificación.</summary>
    /// <returns><c>null</c> si su identificación no es un RIF completo.</returns>
    public static string? Rif(this FiscalParty? party) => Rif(party?.IdType, party?.IdNumber, party?.CheckDigit);

    public static string? Rif(this CompanyProfile company) => Rif(company.Fiscal.TaxIdType, company.Fiscal.TaxId, company.Fiscal.TaxIdCheckDigit);

    private static string? Rif(string? type, string? number, string? checkDigit) =>
        type == VenezuelanPartyIdValidator.Rif && !string.IsNullOrEmpty(number) && !string.IsNullOrEmpty(checkDigit) ? number + checkDigit : null;

    /// <summary>Con punto decimal, dos decimales y sin separador de miles.</summary>
    public static string Number(decimal value) => value.ToString("F2", CultureInfo.InvariantCulture);

    public static string Date(DateOnly date, string format) => date.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>Si no cabe, se quitan los primeros caracteres: los últimos son los que distinguen un número de otro.</summary>
    public static string Last(string text, int length) => text.Length > length ? text[^length..] : text;

    public static string FileName(string code, LegalReportInput input, string extension) =>
        string.Create(CultureInfo.InvariantCulture, $"{code}-{input.From:yyyyMMdd}-{input.To:yyyyMMdd}.{extension}");

    /// <summary>Mejor sin archivo que con uno que el portal devuelve.</summary>
    public static Result<LegalReportFile> Unmapped(string column, string? value, string? document) => Result.Failure<LegalReportFile>(
        LegalReportErrors.ValueUnmapped.With("column", column).With("value", value ?? string.Empty).With("document", document ?? string.Empty));
}

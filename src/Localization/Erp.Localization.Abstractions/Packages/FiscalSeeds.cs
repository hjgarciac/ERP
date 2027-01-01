namespace Erp.Localization.Abstractions.Packages;

/// <summary>Vencimiento de una obligación para un periodo, según cómo termine la identificación de la empresa.</summary>
/// <param name="Obligation">Su nombre es la traducción <c>localization.obligations.{obligation}</c>.</param>
/// <param name="PeriodStart">Primer día del periodo que se declara.</param>
/// <param name="PeriodEnd">Último día del periodo.</param>
/// <param name="DueDates">
/// Último día para cumplir por terminación de la identificación, sin dígito de verificación salvo que
/// <paramref name="IncludesCheckDigit"/> diga lo contrario: una o dos cifras; gana la más larga. <c>*</c> = cualquiera. Entre todas deben cubrir
/// cualquier número.
/// </param>
/// <param name="AppliesTo">
/// Valores que debe tener la empresa al cierre del periodo, por atributo fiscal; basta uno de cada lista. <c>null</c> = todas.
/// </param>
/// <param name="Group">Distingue dos calendarios de la misma obligación y periodo para empresas distintas.</param>
/// <param name="IncludesCheckDigit">La terminación cuenta el dígito de verificación, que es la última cifra de la identificación.</param>
public sealed record FiscalDeadlineSeed(
    string Obligation,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    IReadOnlyDictionary<string, DateOnly> DueDates,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? AppliesTo = null,
    string? Group = null,
    bool IncludesCheckDigit = false) : IPackageSeed
{
    /// <summary>Terminación que vale para cualquier identificación.</summary>
    public const string AnyEnding = "*";

    public string Key => FormattableString.Invariant($"{Name}@{PeriodStart:yyyy-MM-dd}");

    internal string Name => Group is null ? Obligation : $"{Obligation}#{Group}";
}

public enum ReportSource
{
    /// <summary>Un dato por línea de cada documento.</summary>
    Lines = 1,

    /// <summary>Un dato por impuesto o retención de cada documento.</summary>
    Taxes = 2,
}

/// <summary>
/// Formato de un reporte legal tabular: qué documentos lee y qué columnas escribe. Las filas con las mismas columnas de texto se
/// juntan y sus importes se suman.
/// </summary>
/// <param name="Report">Código del reporte que lo usa.</param>
/// <param name="Code">Código del formato; su nombre es la traducción <c>localization.reports.{report}.formats.{code}</c>.</param>
/// <param name="Documents">Tipos de documento que lee, con <c>1</c> si suman o <c>-1</c> si restan (las notas crédito).</param>
/// <param name="Year">Año gravable; <c>null</c> = cualquiera. Uno con año gana al que no lo tiene.</param>
/// <param name="Version">Versión oficial del formato.</param>
/// <param name="Taxes">Solo estos impuestos o retenciones; <c>null</c> = todos. Solo con <see cref="ReportSource.Taxes"/>.</param>
/// <param name="Withholding">Solo retenciones, o solo impuestos; <c>null</c> = ambos. Solo con <see cref="ReportSource.Taxes"/>.</param>
/// <param name="Delimiter">Un carácter; <c>\t</c> = tabulador.</param>
/// <param name="DateFormat">Formato .NET de las fechas.</param>
public sealed record ReportFormatSeed(
    string Report,
    string Code,
    IReadOnlyDictionary<string, int> Documents,
    IReadOnlyList<ReportColumnSeed> Columns,
    int? Year = null,
    int Version = 1,
    ReportSource Source = ReportSource.Lines,
    IReadOnlyList<string>? Taxes = null,
    bool? Withholding = null,
    string Delimiter = ",",
    string DateFormat = "yyyy-MM-dd",
    string DecimalSeparator = ".",
    bool IncludeHeader = true) : IPackageSeed
{
    public string Key => FormattableString.Invariant($"{Report}/{Code}@{Year}");
}

/// <summary>Columna de un formato.</summary>
/// <param name="Header">Encabezado, tal como lo pide el organismo.</param>
/// <param name="Field">Uno de <see cref="Fiscal.ReportFields"/>.</param>
/// <param name="Value">Texto fijo de <see cref="Fiscal.ReportFields.Constant"/>.</param>
/// <param name="Map">
/// Cambia el dato por el código oficial. <c>*</c> = cualquier otro; si no está y aparece un valor sin código, el reporte falla en lugar
/// de salir incompleto.
/// </param>
/// <param name="Taxes">Impuestos que suma una columna de importe de impuestos.</param>
/// <param name="Decimals">Decimales de los importes. Se redondea al final, sobre la suma.</param>
public sealed record ReportColumnSeed(
    string Header,
    string Field,
    string? Value = null,
    IReadOnlyDictionary<string, string>? Map = null,
    IReadOnlyList<string>? Taxes = null,
    int Decimals = 2);

public enum PrintFieldPlace
{
    /// <summary>Junto a los datos de quien emite.</summary>
    Company = 1,

    /// <summary>Junto a los del tercero.</summary>
    Party = 2,

    /// <summary>Con la fecha y la moneda del documento.</summary>
    Document = 3,

    /// <summary>Al pie.</summary>
    Footer = 4,

    /// <summary>En cada línea. Solo para <see cref="PrintFieldSource.ProductCode"/>, que la plantilla lee en <c>line.code</c>.</summary>
    Line = 5,
}

public enum PrintFieldSource
{
    /// <summary>Atributo fiscal de la empresa, en la fecha del documento.</summary>
    CompanyAttribute = 1,

    /// <summary>Atributo fiscal del tercero, en la fecha del documento.</summary>
    PartyAttribute = 2,

    /// <summary>Campo de país del documento (<c>ext</c>).</summary>
    Ext = 3,

    /// <summary>Dato de la serie que lo numeró: uno de <see cref="NumberingFields"/>.</summary>
    Numbering = 4,

    /// <summary>Leyenda fija: la traducción <c>localization.print.{code}.text</c>.</summary>
    Text = 5,

    /// <summary>Dónde encontrar al tercero: uno de <see cref="PartyContactFields"/>, como esté al imprimir.</summary>
    PartyContact = 6,

    /// <summary>Hora de emisión en la zona de la sucursal, con el formato .NET que diga el campo (<c>HH:mm:ss</c>).</summary>
    IssueTime = 7,

    /// <summary>Código del producto de cada línea.</summary>
    ProductCode = 8,
}

/// <summary>Dato que se imprime en unos documentos además de los comunes.</summary>
/// <param name="Code">Su rótulo es la traducción <c>localization.print.{code}</c>; una leyenda no lleva rótulo.</param>
/// <param name="DocumentTypes">Tipos del núcleo en los que sale.</param>
/// <param name="Field">Qué atributo, campo o dato de la serie, o el formato de la hora; una leyenda y el código del producto no lo usan.</param>
/// <param name="Order">Posición entre los del mismo lugar.</param>
public sealed record PrintFieldSeed(
    string Code,
    IReadOnlyList<string> DocumentTypes,
    PrintFieldPlace Place,
    PrintFieldSource Source,
    string? Field = null,
    int Order = 0) : IPackageSeed
{
    public string Key => Code;
}

/// <summary>Datos de una serie de numeración que se pueden imprimir.</summary>
public static class NumberingFields
{
    public const string Prefix = "prefix";
    public const string Range = "range";
    public const string ValidFrom = "valid_from";
    public const string ValidTo = "valid_to";

    public static IReadOnlyList<string> All { get; } = [Prefix, Range, ValidFrom, ValidTo];
}

/// <summary>Datos de contacto de un tercero que se pueden imprimir.</summary>
public static class PartyContactFields
{
    /// <summary>La dirección principal o, si no tiene, la primera activa.</summary>
    public const string Address = "address";

    /// <summary>El correo al que se le envían sus documentos.</summary>
    public const string Email = "email";

    public static IReadOnlyList<string> All { get; } = [Address, Email];
}

/// <summary>Cuántos años se conserva un tipo de documento.</summary>
/// <param name="ValidFrom">Primera fecha de documento a la que se aplica.</param>
public sealed record DocumentRetentionSeed(string DocumentType, int Years, DateOnly ValidFrom, DateOnly? ValidTo = null) : IPackageSeed
{
    public string Key => FormattableString.Invariant($"{DocumentType}@{ValidFrom:yyyy-MM-dd}");
}

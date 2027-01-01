using System.Text.Json;
using System.Text.Json.Serialization;
using Erp.Rules;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>Un dato de un paquete; se reemplaza en una versión posterior si repite la clave.</summary>
public interface IPackageSeed
{
    [JsonIgnore]
    string Key { get; }
}

/// <summary>Impuesto o retención con sus tarifas.</summary>
/// <param name="Code">El que dan las reglas como <c>tax.code</c>.</param>
/// <param name="Rates">Tarifas por periodo.</param>
/// <param name="Withholding">Es retención: no cambia el total, sí lo que se paga.</param>
/// <param name="Certificate">
/// Quien la practica entrega un comprobante: el que emitimos al proveedor y el que nos da el cliente. Solo en una retención.
/// </param>
public sealed record TaxSeed(string Code, IReadOnlyList<TaxRateSeed> Rates, bool Withholding = false, bool Certificate = false) : IPackageSeed
{
    public string Key => Code;
}

/// <summary>Tarifa de un impuesto durante unas fechas.</summary>
/// <param name="Percent">19 = 19 %.</param>
/// <param name="ValidTo">Último día, incluido; <c>null</c> = sin fin.</param>
public sealed record TaxRateSeed(string Code, decimal Percent, DateOnly ValidFrom, DateOnly? ValidTo = null);

/// <summary>Regla que se publica en el motor (ADR-0014).</summary>
/// <param name="Set">Conjunto base que extiende: <see cref="Taxes.TaxRuleBaseSets"/>.</param>
/// <param name="Condition">JSON de condición del motor; <c>null</c> = siempre.</param>
/// <param name="Outcome">JSON con los campos del resultado.</param>
public sealed record RuleSeed(
    string Set,
    string Code,
    int Priority,
    DateOnly ValidFrom,
    JsonElement Outcome,
    JsonElement? Condition = null,
    DateOnly? ValidTo = null,
    RuleCombination Combination = RuleCombination.Cumulative,
    string? Description = null) : IPackageSeed
{
    public string Key => Set + "/" + Code;
}

/// <summary>Valor de una unidad con la que la ley expresa umbrales.</summary>
/// <param name="Code">Empieza por <c>{paquete}_</c>: las unidades son comunes a todo el tenant.</param>
/// <param name="Value">Fijo, en la moneda del país; o en la de <paramref name="Rate"/>, si está ligada a una tasa.</param>
/// <param name="ValidFrom">Primer día.</param>
/// <param name="ValidTo">Último día, incluido; <c>null</c> = sin fin.</param>
/// <param name="Rate">Tasa a la que está ligada: vale cada día lo que diga ella. Solo la admiten las reglas de documentos (<c>taxes</c>).</param>
public sealed record ValueUnitSeed(
    string Code, decimal Value, DateOnly ValidFrom, DateOnly? ValidTo = null, ValueUnitRate? Rate = null) : IPackageSeed
{
    public string Key => FormattableString.Invariant($"{Code}@{ValidFrom:yyyy-MM-dd}");
}

/// <summary>Documento legal del país y el tipo del núcleo que lo representa.</summary>
/// <param name="Code">Código legal.</param>
/// <param name="DocumentType">Tipo del núcleo (<c>modulo.tipo</c>).</param>
public sealed record DocumentTypeSeed(string Code, string DocumentType, DateOnly ValidFrom, DateOnly? ValidTo = null) : IPackageSeed
{
    public string Key => FormattableString.Invariant($"{Code}/{DocumentType}@{ValidFrom:yyyy-MM-dd}");
}

/// <summary>Equivalencia legal de un tipo de identificación que declara el validador del paquete.</summary>
/// <param name="Code">Empieza por <c>{paquete}_</c>.</param>
public sealed record IdTypeSeed(string Code, string LegalCode) : IPackageSeed
{
    public string Key => Code;
}

public enum FiscalAttributeScope
{
    /// <summary>Del tercero, con vigencia.</summary>
    Party = 1,

    /// <summary>De la empresa; se guarda en sus campos de país (<c>ext</c>).</summary>
    Company = 2,
}

/// <summary>Atributo fiscal de un tercero o de la empresa.</summary>
/// <param name="Code"><c>grupo.nombre</c>.</param>
/// <param name="Options">Valores admitidos; ninguno = texto libre.</param>
/// <param name="Required">La empresa debe tenerlo para activar el paquete.</param>
/// <param name="TaxInput">Dato de las reglas de impuestos que alimenta (<see cref="Taxes.TaxRuleInputs"/>); <c>null</c> = ninguno.</param>
/// <param name="Multiple">Puede tener varios valores a la vez. No admite <paramref name="TaxInput"/>: las reglas esperan uno.</param>
public sealed record FiscalAttributeSeed(
    string Code,
    FiscalAttributeScope Scope,
    IReadOnlyList<string>? Options = null,
    bool Required = false,
    string? TaxInput = null,
    bool Multiple = false) : IPackageSeed
{
    public string Key => $"{Scope}/{Code}";
}

/// <summary>Categoría fiscal de producto, por la que preguntan las reglas de impuestos.</summary>
public sealed record ProductTaxCategorySeed(string Code) : IPackageSeed
{
    public string Key => Code;
}

/// <summary>Concepto de retención de producto, por el que preguntan las reglas de impuestos.</summary>
public sealed record ProductWithholdingCategorySeed(string Code) : IPackageSeed
{
    public string Key => Code;
}

/// <summary>Plantilla de impresión (Liquid) de un tipo de documento.</summary>
public sealed record TemplateSeed(string DocumentType, string Content) : IPackageSeed
{
    public string Key => DocumentType;
}

/// <summary>Un dato del paquete tal como se guarda por empresa.</summary>
/// <param name="Kind"><see cref="PackageItemKinds"/>.</param>
/// <param name="Code">Único en su clase y fecha de inicio.</param>
/// <param name="Data">Objeto JSON con el resto.</param>
public sealed record PackageItem(string Kind, string Code, DateOnly? ValidFrom, DateOnly? ValidTo, string Data);

public static class PackageItemKinds
{
    public const string Tax = "tax";
    public const string TaxRate = "tax_rate";
    public const string DocumentType = "document_type";
    public const string IdType = "id_type";
    public const string FiscalAttribute = "fiscal_attribute";
    public const string ProductTaxCategory = "product_tax_category";
    public const string ProductWithholdingCategory = "product_withholding_category";
    public const string Template = "template";
    public const string FiscalDeadline = "fiscal_deadline";
    public const string ReportFormat = "report_format";
    public const string PrintField = "print_field";
    public const string DocumentRetention = "document_retention";
}

/// <summary>Datos de un paquete en una de sus versiones, ya con lo que traían las anteriores.</summary>
public sealed record PackageData
{
    public static readonly PackageData Empty = new();

    public IReadOnlyList<TaxSeed> Taxes { get; init; } = [];

    public IReadOnlyList<RuleSeed> Rules { get; init; } = [];

    public IReadOnlyList<ValueUnitSeed> ValueUnits { get; init; } = [];

    public IReadOnlyList<DocumentTypeSeed> DocumentTypes { get; init; } = [];

    public IReadOnlyList<IdTypeSeed> IdTypes { get; init; } = [];

    public IReadOnlyList<FiscalAttributeSeed> FiscalAttributes { get; init; } = [];

    public IReadOnlyList<ProductTaxCategorySeed> ProductTaxCategories { get; init; } = [];

    public IReadOnlyList<ProductWithholdingCategorySeed> ProductWithholdingCategories { get; init; } = [];

    public IReadOnlyList<TemplateSeed> Templates { get; init; } = [];

    public IReadOnlyList<FiscalDeadlineSeed> FiscalDeadlines { get; init; } = [];

    public IReadOnlyList<ReportFormatSeed> ReportFormats { get; init; } = [];

    public IReadOnlyList<PrintFieldSeed> PrintFields { get; init; } = [];

    public IReadOnlyList<DocumentRetentionSeed> DocumentRetentions { get; init; } = [];

    /// <summary>
    /// Lo que se guarda por empresa. Las reglas y las unidades no están: viven en el motor de reglas, que tiene sus propias
    /// versiones.
    /// </summary>
    public IReadOnlyList<PackageItem> ToItems() =>
    [
        .. Taxes.Select(t => Item(
            PackageItemKinds.Tax, t.Code, null, null, t.Certificate ? new { t.Withholding, t.Certificate } : (object)new { t.Withholding })),
        .. Taxes.SelectMany(t => t.Rates.Select(r =>
            Item(PackageItemKinds.TaxRate, $"{t.Code}.{r.Code}", r.ValidFrom, r.ValidTo, new { Tax = t.Code, r.Percent }))),
        .. DocumentTypes.Select(d =>
            Item(PackageItemKinds.DocumentType, $"{d.Code}/{d.DocumentType}", d.ValidFrom, d.ValidTo, new { LegalCode = d.Code, d.DocumentType })),
        .. IdTypes.Select(i => Item(PackageItemKinds.IdType, i.Code, null, null, new { i.LegalCode })),
        .. FiscalAttributes.Select(a => Item(
            PackageItemKinds.FiscalAttribute, $"{Json.Name(a.Scope)}/{a.Code}", null, null, new { a.Scope, a.Options, a.Required, a.TaxInput, a.Multiple })),
        .. ProductTaxCategories.Select(c => Item(PackageItemKinds.ProductTaxCategory, c.Code, null, null, new { })),
        .. ProductWithholdingCategories.Select(c => Item(PackageItemKinds.ProductWithholdingCategory, c.Code, null, null, new { })),
        .. Templates.Select(t => Item(PackageItemKinds.Template, t.DocumentType, null, null, new { t.Content })),
        .. FiscalDeadlines.Select(d => Item(
            PackageItemKinds.FiscalDeadline, d.Name, d.PeriodStart, d.PeriodEnd, new { d.Obligation, d.DueDates, d.AppliesTo })),
        .. ReportFormats.Select(f => Item(PackageItemKinds.ReportFormat, f.Key, null, null, f)),
        .. PrintFields.Select(f => Item(PackageItemKinds.PrintField, f.Code, null, null, f)),
        .. DocumentRetentions.Select(r => Item(PackageItemKinds.DocumentRetention, r.DocumentType, r.ValidFrom, r.ValidTo, new { r.Years })),
    ];

    private static PackageItem Item(string kind, string code, DateOnly? from, DateOnly? to, object data) =>
        new(kind, code, from, to, JsonSerializer.Serialize(data, Json.Options));

    internal static class Json
    {
        /// <summary>Un campo mal escrito es un error del paquete, no algo que ignorar: podría ser una tarifa.</summary>
        public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
        {
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new SemanticVersionConverter() },
        };

        public static string Name(FiscalAttributeScope scope) => scope == FiscalAttributeScope.Party ? "party" : "company";
    }

    private sealed class SemanticVersionConverter : JsonConverter<SemanticVersion>
    {
        public override SemanticVersion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            SemanticVersion.TryParse(reader.GetString(), out var version) ? version : throw new JsonException("Versión inválida: debe ser MAYOR.MENOR.PARCHE.");

        public override void Write(Utf8JsonWriter writer, SemanticVersion value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}

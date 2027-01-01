using System.Text.Json;
using System.Text.Json.Serialization;
using Erp.BuildingBlocks.Modules;
using Erp.Localization.Abstractions.Packages;

namespace Erp.LocalizationConformance;

/// <summary>Datos con los que la suite crea la empresa y el tercero de un paquete (<c>Golden/profile.json</c>).</summary>
/// <param name="TaxCategory">Categoría fiscal gravada de los productos.</param>
public sealed record PackageProfile(string Package, SampleCompany Company, SampleParty Party, string? TaxCategory = null)
{
    /// <summary>Para un paquete en construcción que aún no trae el suyo.</summary>
    public static PackageProfile Generic(string package) =>
        new(package, new SampleCompany(), new SampleParty { IdType = "tax_id", IdNumber = "900800700" });
}

public sealed record SampleCompany
{
    public string? TaxIdType { get; init; }

    public string? TaxId { get; init; }

    /// <summary>Municipio de la sucursal que emite.</summary>
    public string? Municipality { get; init; }

    public IReadOnlyDictionary<string, string> Ext { get; init; } = new Dictionary<string, string>();
}

public sealed record SampleParty
{
    public string? IdType { get; init; }

    public string? IdNumber { get; init; }

    public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
}

/// <summary>Caso dorado: un documento y el resultado exacto que debe dar.</summary>
/// <param name="Description">Qué comprueba.</param>
/// <param name="Date">Fecha del documento: decide qué tarifas rigen.</param>
/// <param name="Company">Lo que cambia respecto del perfil.</param>
/// <param name="Party">Lo que cambia respecto del perfil.</param>
/// <param name="Currency"><c>null</c> = la moneda base del paquete.</param>
/// <param name="Rates">Tasas de cambio que se registran antes, para las unidades de valor ligadas a una.</param>
public sealed record GoldenCase(
    string Package,
    string Description,
    string DocumentType,
    DateOnly Date,
    IReadOnlyList<GoldenLine> Lines,
    GoldenResult Expected,
    SampleCompany? Company = null,
    SampleParty? Party = null,
    string? Currency = null,
    IReadOnlyList<GoldenRate>? Rates = null);

/// <summary>Tasa hacia la moneda del paquete; sin hora, rige desde el comienzo del día.</summary>
public sealed record GoldenRate(string From, string RateType, DateOnly Date, decimal Rate, TimeOnly Time = default);

public sealed record GoldenLine(
    decimal Quantity, decimal UnitPrice, string? TaxCategory = null, decimal DiscountPercent = 0, bool PriceIncludesTax = false,
    string? WithholdingCategory = null);

/// <param name="Taxes">En cualquier orden.</param>
public sealed record GoldenResult(
    decimal Net, decimal Tax, decimal Withholding, decimal Total, decimal Payable, IReadOnlyList<GoldenTax> Taxes);

public sealed record GoldenTax(string Code, decimal Rate, decimal Base, decimal Amount, bool Withholding = false);

/// <summary>Paquetes instalados y sus archivos dorados.</summary>
public static class GoldenFiles
{
    /// <summary>Idiomas en los que un paquete debe traer sus textos.</summary>
    public static readonly string[] Languages = ["es-CO", "en-US"];

    private const string ProfileName = "profile.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Un campo mal escrito en un caso dorado daría por bueno algo que no se comprobó.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Golden");

    public static IReadOnlyList<LocalizationPackage> Packages { get; } =
        [.. ModuleDiscovery.Discover(AppContext.BaseDirectory).OfType<LocalizationPackageModule>().Select(m => m.Package)];

    public static IReadOnlyDictionary<string, GoldenCase> Cases { get; } = Files()
        .Where(f => Path.GetFileName(f) != ProfileName)
        .ToDictionary(f => Path.GetRelativePath(Root, f).Replace('\\', '/'), Read<GoldenCase>, StringComparer.Ordinal);

    private static IReadOnlyList<PackageProfile> Profiles { get; } =
        [.. Files().Where(f => Path.GetFileName(f) == ProfileName).Select(Read<PackageProfile>)];

    public static TheoryData<string> PackageCodes => [.. Packages.Select(p => p.Manifest.Code)];

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    public static LocalizationPackage PackageOf(string code) => Packages.Single(p => p.Manifest.Code == code);

    /// <summary><c>null</c> si el paquete no lo trae.</summary>
    public static PackageProfile? ProfileOf(string code) => Profiles.SingleOrDefault(p => p.Package == code);

    private static IEnumerable<string> Files() =>
        Directory.Exists(Root) ? Directory.EnumerateFiles(Root, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal) : [];

    private static T Read<T>(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)!;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"{path}: {ex.Message}", ex);
        }
    }
}

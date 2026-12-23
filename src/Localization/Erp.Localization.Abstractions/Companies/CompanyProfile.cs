using System.Globalization;
using System.Text.Json;
using Erp.Localization.Abstractions.Packages;
using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Companies;

/// <summary>Paquete de país que una empresa tiene activo y en qué versión de sus datos.</summary>
public sealed record ActivePackage(string Code, SemanticVersion Version);

/// <summary>Datos fiscales de una empresa, cuyo significado solo conoce el paquete de país.</summary>
/// <param name="TaxIdType">Tipo de identificación.</param>
/// <param name="TaxId">Número.</param>
/// <param name="TaxIdCheckDigit">Dígito de verificación, donde exista.</param>
/// <param name="Ext">Objeto JSON con los campos del país; cada valor lo lee <see cref="CompanyAttributePeriod.Read"/>.</param>
public sealed record CompanyFiscalData(string? TaxIdType, string? TaxId, string? TaxIdCheckDigit, string Ext)
{
    /// <summary>
    /// Valor de un campo en una fecha; <c>null</c> si no lo tiene o no estaba vigente. Si admite varios, use <see cref="AttributesOn"/>.
    /// </summary>
    public string? AttributeOn(string code, DateOnly date)
    {
        using var fields = JsonDocument.Parse(Ext);
        return fields.RootElement.TryGetProperty(code, out var value)
            ? CompanyAttributePeriod.Read(value)?.FirstOrDefault(p => p.Includes(date))?.Value
            : null;
    }

    /// <summary>Todos los valores en una fecha de un campo que admite varios a la vez.</summary>
    public IReadOnlyList<string> AttributesOn(string code, DateOnly date)
    {
        using var fields = JsonDocument.Parse(Ext);
        return fields.RootElement.TryGetProperty(code, out var value)
            ? [.. (CompanyAttributePeriod.Read(value, multiple: true) ?? []).Where(p => p.Includes(date)).Select(p => p.Value)]
            : [];
    }
}

/// <summary>Valor de un campo fiscal de la empresa entre dos fechas, ambas incluidas.</summary>
/// <param name="From"><c>null</c> = desde siempre.</param>
/// <param name="To"><c>null</c> = sin fin.</param>
public sealed record CompanyAttributePeriod(string Value, DateOnly? From = null, DateOnly? To = null)
{
    private const string DateFormat = "yyyy-MM-dd";

    public bool Includes(DateOnly date) => (From is null || From <= date) && (To is null || To >= date);

    /// <summary>
    /// Lee un campo: un texto si vale siempre lo mismo, o una lista de <c>{ "value", "from", "to" }</c> si cambia con el tiempo.
    /// </summary>
    /// <param name="multiple">Admite varios valores a la vez: solo chocan los periodos de un mismo valor.</param>
    /// <returns>Los periodos en orden; <c>null</c> si el formato no es válido o dos periodos coinciden en alguna fecha.</returns>
    public static IReadOnlyList<CompanyAttributePeriod>? Read(JsonElement field, bool multiple = false)
    {
        if (field.ValueKind == JsonValueKind.String)
        {
            return field.GetString() is { Length: > 0 } always ? [new CompanyAttributePeriod(always)] : null;
        }

        if (field.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var periods = new List<CompanyAttributePeriod>();
        foreach (var item in field.EnumerateArray())
        {
            if (ReadPeriod(item) is not { } period)
            {
                return null;
            }

            periods.Add(period);
        }

        periods.Sort((a, b) => Nullable.Compare(a.From, b.From));
        var overlap = multiple
            ? periods.GroupBy(p => p.Value, StringComparer.Ordinal).Any(g => Overlap([.. g]))
            : Overlap(periods);
        return periods.Count == 0 || overlap ? null : periods;
    }

    private static bool Overlap(IReadOnlyList<CompanyAttributePeriod> ordered) =>
        ordered.Zip(ordered.Skip(1)).Any(p => p.First.To is not { } end || p.Second.From is not { } start || start <= end);

    private static CompanyAttributePeriod? ReadPeriod(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Any(p => p.Name is not ("value" or "from" or "to")) ||
            !item.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } text ||
            !TryReadDate(item, "from", out var from) || !TryReadDate(item, "to", out var to) || from > to)
        {
            return null;
        }

        return new CompanyAttributePeriod(text, from, to);
    }

    private static bool TryReadDate(JsonElement item, string name, out DateOnly? date)
    {
        date = null;
        if (!item.TryGetProperty(name, out var field) || field.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (field.ValueKind != JsonValueKind.String ||
            !DateOnly.TryParseExact(field.GetString(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }
}

/// <summary>Lo que las extensiones necesitan saber de una empresa.</summary>
/// <param name="Country">ISO 3166-1, dos letras.</param>
/// <param name="BaseCurrency">ISO 4217.</param>
/// <param name="Package"><c>null</c> si no tiene ninguno.</param>
public sealed record CompanyProfile(
    Guid Id, string LegalName, string Country, string BaseCurrency, CompanyFiscalData Fiscal, ActivePackage? Package);

/// <summary>Empresas del tenant actual. Lo implementa el módulo de organización; no comprueba permisos.</summary>
public interface ICompanyProfiles
{
    Task<CompanyProfile?> FindAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Todas, también las inactivas: siguen teniendo documentos.</summary>
    Task<IReadOnlyList<CompanyProfile>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>Errores del mecanismo de paquetes; sus códigos son contrato público.</summary>
public static class LocalizationErrors
{
    public static readonly Error PackageNotInstalled = Error.Conflict(
        "localization.package_not_installed", "El paquete de localización de la empresa no está instalado.");

    /// <summary>El paquete trae reglas de impuestos pero aún no se han publicado en el tenant.</summary>
    public static readonly Error RulesNotReady = Error.Conflict(
        "localization.rules_not_ready", "Las reglas de impuestos del paquete de localización aún no están publicadas.");

    /// <summary>El documento ya pasó por el organismo fiscal: se corrige con una nota.</summary>
    public static readonly Error CreditNoteRequired = Error.Conflict(
        "localization.credit_note_required", "El documento ya no se puede anular: se corrige con una nota crédito.");
}

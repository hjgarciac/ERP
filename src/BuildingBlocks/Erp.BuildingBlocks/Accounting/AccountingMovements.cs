using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Accounting;

/// <summary>
/// Movimientos contables que aporta un módulo para la exportación del MVP (ADR-0010): cada documento operativo se expresa como
/// un asiento balanceado en la moneda de la empresa, con cuentas por <em>categoría</em>. El software contable del cliente recibe
/// la cuenta que el formato de exportación mapea a cada categoría. Lo implementa cada módulo dueño de los documentos y lo
/// consume el módulo de cartera, que arma el archivo. No comprueba permisos: ya lo hizo quien exporta.
/// </summary>
public interface IAccountingMovementSource
{
    /// <summary>Código estable de la fuente (<c>sales</c>, <c>purchasing</c>, <c>inventory</c>, <c>receivables</c>...).</summary>
    string Source { get; }

    /// <summary>Movimientos de la empresa con fecha contable dentro del rango (ambos extremos incluidos).</summary>
    Task<IReadOnlyList<AccountingMovement>> ListAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>Una línea de un asiento. Las líneas de un mismo <see cref="DocumentId"/> suman débitos = créditos.</summary>
/// <param name="Date">Fecha contable.</param>
/// <param name="Source">Fuente que la generó (<see cref="IAccountingMovementSource.Source"/>).</param>
/// <param name="DocumentType">Tipo del documento de origen (<c>modulo.tipo</c>).</param>
/// <param name="DocumentId">Documento de origen; agrupa las líneas del asiento.</param>
/// <param name="Number">Número impreso del documento, si lo tiene.</param>
/// <param name="PartyId">Tercero, si lo hay.</param>
/// <param name="Category">Categoría contable (p. ej. <c>sales.revenue.general</c>); se mapea a una cuenta al exportar.</param>
/// <param name="Debit">Débito en la moneda de la empresa (0 si es crédito).</param>
/// <param name="Credit">Crédito en la moneda de la empresa (0 si es débito).</param>
/// <param name="Currency">Moneda del documento.</param>
/// <param name="Amount">Importe con signo en la moneda del documento (positivo = débito).</param>
/// <param name="Rate">Tasa usada: unidades de la moneda de la empresa por una del documento.</param>
/// <param name="Description">Texto libre para la línea.</param>
public sealed record AccountingMovement(
    DateOnly Date,
    string Source,
    string DocumentType,
    Guid DocumentId,
    string? Number,
    Guid? PartyId,
    string Category,
    decimal Debit,
    decimal Credit,
    string Currency,
    decimal Amount,
    decimal Rate,
    string? Description = null)
{
    /// <summary>Una línea con un valor con signo en la moneda de la empresa: positivo va al débito, negativo al crédito.</summary>
    public static AccountingMovement Of(
        DateOnly date, string source, string documentType, Guid documentId, string? number, Guid? partyId, string category,
        decimal baseAmount, string currency, decimal amount, decimal rate, string? description = null) =>
        new(
            date, source, documentType, documentId, number, partyId, category,
            baseAmount > 0 ? baseAmount : 0m, baseAmount < 0 ? -baseAmount : 0m, currency, amount, rate, description);
}

/// <summary>Ayudas para categorías contables.</summary>
public static class AccountingCategories
{
    /// <summary>
    /// Categorías de la más concreta a la más general: <c>sales.revenue.general</c>, <c>sales.revenue</c>, <c>sales</c>. El
    /// formato de exportación usa la primera que tenga cuenta.
    /// </summary>
    public static IEnumerable<string> Fallbacks(string category)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        var current = category;
        while (true)
        {
            yield return current;
            var dot = current.LastIndexOf('.');
            if (dot <= 0)
            {
                yield break;
            }

            current = current[..dot];
        }
    }

    /// <summary>Normaliza un sufijo libre (código de impuesto, categoría de producto) para usarlo dentro de una categoría.</summary>
    public static string Segment(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? "general"
            : new string([.. value.Trim().ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')]);
}

public static class AccountingServiceCollectionExtensions
{
    /// <summary>Registra una fuente de movimientos contables.</summary>
    public static IServiceCollection AddAccountingSource<TSource>(this IServiceCollection services)
        where TSource : class, IAccountingMovementSource
    {
        services.AddScoped<IAccountingMovementSource, TSource>();
        return services;
    }
}

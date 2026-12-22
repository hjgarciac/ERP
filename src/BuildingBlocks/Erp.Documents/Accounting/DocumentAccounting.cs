using Erp.BuildingBlocks.Accounting;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Documents.Accounting;

/// <summary>
/// Cómo se contabiliza un tipo de documento del motor (exportación contable del MVP, ADR-0010). Las categorías se forman con el
/// prefijo: <c>{prefix}.{lineCategory}.{categoría de impuesto del producto}</c> para las líneas, <c>{prefix}.tax.{código}</c>,
/// <c>{prefix}.withholding.{código}</c> y <c>{prefix}.rounding</c>; el tercero va a <paramref name="PartyCategory"/>.
/// </summary>
/// <param name="DocumentType">Tipo (<c>modulo.tipo</c>).</param>
/// <param name="PartyIsDebit">
/// El tercero queda debiendo (factura de venta: débito al cliente) o se le debe (factura de compra: crédito al proveedor). Las
/// notas crédito lo invierten.
/// </param>
/// <param name="Prefix">Prefijo de las categorías de líneas, impuestos, retenciones y redondeo.</param>
/// <param name="LineCategory">Segmento de las líneas: <c>revenue</c>, <c>expense</c>...</param>
/// <param name="PartyCategory">Categoría del tercero: <c>receivables.customer</c>, <c>payables.supplier</c>.</param>
public sealed record DocumentPostingProfile(string DocumentType, bool PartyIsDebit, string Prefix, string LineCategory, string PartyCategory)
{
    /// <summary>
    /// El asiento de un documento emitido, en la moneda de la empresa. Cada importe se convierte con la tasa del documento y se
    /// redondea a 4 decimales; la diferencia de redondeo queda en la línea del tercero, para que débitos y créditos cuadren.
    /// </summary>
    public IReadOnlyList<AccountingMovement> Post(Document document, string source)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sign = PartyIsDebit ? 1m : -1m;
        var rate = document.ExchangeRate;
        var date = document.PostingDate ?? document.DocumentDate ?? DateOnly.MinValue;
        var parts = new List<(string Category, decimal Amount)>();

        // Las líneas y los impuestos van al lado contrario del tercero; las retenciones, al mismo.
        parts.AddRange(document.Lines.Where(l => l.Kind == DocumentLineKind.Item)
            .GroupBy(l => $"{Prefix}.{LineCategory}.{AccountingCategories.Segment(l.TaxCategory)}", StringComparer.Ordinal)
            .Select(g => (g.Key, -sign * g.Sum(l => l.NetAmount))));
        parts.AddRange(document.Taxes.Where(t => !t.IsWithholding)
            .GroupBy(t => $"{Prefix}.tax.{AccountingCategories.Segment(t.TaxCode)}", StringComparer.Ordinal)
            .Select(g => (g.Key, -sign * g.Sum(t => t.Amount))));
        parts.AddRange(document.Taxes.Where(t => t.IsWithholding)
            .GroupBy(t => $"{Prefix}.withholding.{AccountingCategories.Segment(t.TaxCode)}", StringComparer.Ordinal)
            .Select(g => (g.Key, sign * g.Sum(t => t.Amount))));
        if (document.RoundingAdjustment != 0)
        {
            parts.Add(($"{Prefix}.rounding", -sign * document.RoundingAdjustment));
        }

        var movements = parts.Where(p => p.Amount != 0)
            .Select(p => Movement(document, source, date, p.Category, Base(p.Amount, rate), p.Amount, rate))
            .ToList();
        var party = -movements.Sum(m => m.Debit - m.Credit);
        var partyAmount = -parts.Sum(p => p.Amount);
        if (party != 0 || partyAmount != 0)
        {
            movements.Insert(0, Movement(document, source, date, PartyCategory, party, partyAmount, rate));
        }

        return movements;
    }

    private static decimal Base(decimal amount, decimal rate) => decimal.Round(amount * rate, 4, MidpointRounding.AwayFromZero);

    private static AccountingMovement Movement(
        Document document, string source, DateOnly date, string category, decimal baseAmount, decimal amount, decimal rate) =>
        AccountingMovement.Of(
            date, source, document.DocumentType, document.Id, document.NumberText, document.PartyId, category, baseAmount,
            document.CurrencyCode, amount, rate);
}

/// <summary>Movimientos de los documentos emitidos (y no anulados) de un módulo, según sus perfiles.</summary>
internal sealed class DocumentAccountingSource<TContext>(TContext db, DocumentAccountingProfiles<TContext> profiles) : IAccountingMovementSource
    where TContext : ModuleDbContext
{
    public string Source => profiles.Source;

    public async Task<IReadOnlyList<AccountingMovement>> ListAsync(
        Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var types = profiles.ByType.Keys.ToList();
        var documents = await db.ExecuteInTenantTransactionAsync(
            ct => db.Set<Document>().AsNoTracking().AsSplitQuery()
                .Include(d => d.Lines).Include(d => d.Taxes)
                .Where(d => d.CompanyId == companyId && types.Contains(d.DocumentType) && d.IssuedAt != null && d.VoidedAt == null &&
                            d.PostingDate >= from && d.PostingDate <= to)
                .OrderBy(d => d.PostingDate).ThenBy(d => d.Id)
                .ToListAsync(ct),
            cancellationToken);
        return [.. documents.SelectMany(d => profiles.ByType[d.DocumentType].Post(d, Source))];
    }
}

/// <summary>Perfiles de los tipos de un módulo.</summary>
internal sealed class DocumentAccountingProfiles<TContext>(string source, IReadOnlyList<DocumentPostingProfile> profiles)
{
    public string Source { get; } = source;

    public IReadOnlyDictionary<string, DocumentPostingProfile> ByType { get; } =
        profiles.ToDictionary(p => p.DocumentType, StringComparer.Ordinal);
}

public static class DocumentAccountingServiceCollectionExtensions
{
    /// <summary>Exporta a contabilidad los documentos de un módulo con estos perfiles (uno por tipo).</summary>
    public static IServiceCollection AddDocumentAccounting<TContext>(
        this IServiceCollection services, string source, params DocumentPostingProfile[] profiles)
        where TContext : ModuleDbContext
    {
        services.AddSingleton(new DocumentAccountingProfiles<TContext>(source, profiles));
        services.AddScoped<IAccountingMovementSource, DocumentAccountingSource<TContext>>();
        return services;
    }
}

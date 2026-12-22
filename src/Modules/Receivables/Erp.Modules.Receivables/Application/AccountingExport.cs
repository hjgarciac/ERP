using Erp.Localization.Abstractions.Parties;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Accounting;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Application;

/// <summary>Una columna del archivo: un dato del movimiento o un texto fijo.</summary>
/// <param name="Header">Encabezado; si falta, el nombre del dato.</param>
/// <param name="Field">Uno de <see cref="ExportFields.All"/>.</param>
/// <param name="Value">Texto de la columna <c>constant</c>.</param>
internal sealed record ExportColumn(string? Header, string Field, string? Value = null);

/// <summary>Formato del archivo contable que pide el software del cliente.</summary>
/// <param name="Accounts">Cuenta por categoría; se usa la más concreta que tenga (ver <see cref="AccountingCategories.Fallbacks"/>).</param>
internal sealed record ExportSpec(
    string Delimiter,
    string DateFormat,
    string DecimalSeparator,
    bool IncludeHeader,
    IReadOnlyList<ExportColumn> Columns,
    IReadOnlyDictionary<string, string> Accounts)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>El formato si no hay uno configurado: todas las columnas, con la categoría donde iría la cuenta.</summary>
    public static ExportSpec Default { get; } = new(
        ",",
        "yyyy-MM-dd",
        ".",
        true,
        [.. ExportFields.All.Where(f => f != ExportFields.Constant).Select(f => new ExportColumn(null, f))],
        new Dictionary<string, string>(StringComparer.Ordinal));

    public static ExportSpec From(ExportLayout layout) => new(
        layout.Delimiter,
        layout.DateFormat,
        layout.DecimalSeparator,
        layout.IncludeHeader,
        JsonSerializer.Deserialize<List<ExportColumn>>(layout.Columns, Json) ?? [],
        JsonSerializer.Deserialize<Dictionary<string, string>>(layout.Accounts, Json) ?? []);

    public static string Write(IReadOnlyList<ExportColumn> columns) => JsonSerializer.Serialize(columns, Json);

    public static string Write(IReadOnlyDictionary<string, string> accounts) => JsonSerializer.Serialize(accounts, Json);

    /// <summary>Cuenta de la categoría o de la más general que tenga una; <c>null</c> si ninguna.</summary>
    public string? AccountOf(string category) =>
        AccountingCategories.Fallbacks(category).Select(c => Accounts.TryGetValue(c, out var account) ? account : null).FirstOrDefault(a => a is not null);
}

/// <summary>Datos que puede llevar una columna.</summary>
internal static class ExportFields
{
    public const string Date = "date";
    public const string Source = "source";
    public const string DocumentType = "document_type";
    public const string DocumentId = "document_id";
    public const string Number = "number";
    public const string PartyId = "party_id";
    public const string PartyIdentification = "party_identification";
    public const string PartyName = "party_name";
    public const string Category = "category";
    public const string Account = "account";
    public const string Debit = "debit";
    public const string Credit = "credit";
    public const string Currency = "currency";
    public const string Amount = "amount";
    public const string Rate = "rate";
    public const string Description = "description";
    public const string Constant = "constant";

    public static readonly IReadOnlyList<string> All =
    [
        Date, Source, DocumentType, DocumentId, Number, PartyId, PartyIdentification, PartyName, Category, Account, Debit, Credit,
        Currency, Amount, Rate, Description, Constant,
    ];
}

/// <summary>El archivo generado.</summary>
/// <param name="Unbalanced">Documentos cuyas líneas no suman débitos = créditos (no debería haber ninguno).</param>
internal sealed record ExportFile(string FileName, byte[] Content, int Movements, decimal Debits, decimal Credits, IReadOnlyList<Guid> Unbalanced);

/// <summary>
/// Exportación contable del MVP: junta los movimientos de todas las fuentes (ventas, compras, inventario, cartera) de un periodo y
/// los escribe en el formato que el cliente configuró para importarlos en su software contable.
/// </summary>
internal sealed class AccountingExport(IEnumerable<IAccountingMovementSource> sources, IPartiesApi parties)
{
    /// <summary>Más de un año en un archivo no es un cierre: es otra cosa.</summary>
    public const int MaxDays = 366;

    public static Result Validate(ExportSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var unknown = spec.Columns.FirstOrDefault(c => !ExportFields.All.Contains(c.Field, StringComparer.Ordinal));
        return unknown is null ? Result.Success() : Result.Failure(ReceivablesErrors.LayoutFieldUnknown.With("field", unknown.Field));
    }

    /// <param name="allowUnmapped">Si una categoría no tiene cuenta, deja la columna de cuenta vacía en vez de fallar.</param>
    public async Task<Result<ExportFile>> GenerateAsync(
        Guid companyId, DateOnly from, DateOnly to, ExportSpec spec, bool allowUnmapped, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (from > to)
        {
            return Result.Failure<ExportFile>(ReceivablesErrors.DateRangeInvalid);
        }

        if (to.DayNumber - from.DayNumber + 1 > MaxDays)
        {
            return Result.Failure<ExportFile>(ReceivablesErrors.RangeTooLong.With("days", MaxDays));
        }

        var valid = Validate(spec);
        if (valid.IsFailure)
        {
            return Result.Failure<ExportFile>(valid.Error);
        }

        var movements = new List<AccountingMovement>();
        foreach (var source in sources.OrderBy(s => s.Source, StringComparer.Ordinal))
        {
            movements.AddRange(await source.ListAsync(companyId, from, to, cancellationToken));
        }

        movements = [.. movements
            .OrderBy(m => m.Date)
            .ThenBy(m => m.Source, StringComparer.Ordinal)
            .ThenBy(m => m.DocumentId)
            .ThenByDescending(m => m.Debit)
            .ThenBy(m => m.Category, StringComparer.Ordinal)];

        var usesAccounts = spec.Columns.Any(c => c.Field == ExportFields.Account);
        var unmapped = usesAccounts && spec.Accounts.Count > 0
            ? movements.Select(m => m.Category).Distinct(StringComparer.Ordinal).Where(c => spec.AccountOf(c) is null).Order(StringComparer.Ordinal).ToList()
            : [];
        if (unmapped.Count > 0 && !allowUnmapped)
        {
            return Result.Failure<ExportFile>(ReceivablesErrors.UnmappedCategories.With("categories", string.Join(",", unmapped)));
        }

        var needsParties = spec.Columns.Any(c => c.Field is ExportFields.PartyName or ExportFields.PartyIdentification);
        var names = needsParties
            ? await parties.GetNamesAsync([.. movements.Where(m => m.PartyId is not null).Select(m => m.PartyId!.Value).Distinct()], cancellationToken)
            : new Dictionary<Guid, PartyName>();

        var csv = new StringBuilder();
        var delimiter = spec.Delimiter == "\\t" ? "\t" : spec.Delimiter;
        if (spec.IncludeHeader)
        {
            csv.AppendJoin(delimiter, spec.Columns.Select(c => Escape(c.Header ?? c.Field, delimiter))).Append("\r\n");
        }

        var number = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        number.NumberDecimalSeparator = spec.DecimalSeparator;
        foreach (var movement in movements)
        {
            csv.AppendJoin(delimiter, spec.Columns.Select(c => Escape(Value(c, movement), delimiter))).Append("\r\n");
        }

        var unbalanced = movements.GroupBy(m => m.DocumentId).Where(g => g.Sum(m => m.Debit) != g.Sum(m => m.Credit)).Select(g => g.Key).ToList();
        var fileName = string.Create(CultureInfo.InvariantCulture, $"movements-{from:yyyyMMdd}-{to:yyyyMMdd}.csv");
        return Result.Success(new ExportFile(
            fileName,
            Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(),
            movements.Count,
            movements.Sum(m => m.Debit),
            movements.Sum(m => m.Credit),
            unbalanced));

        string Value(ExportColumn column, AccountingMovement m) => column.Field switch
        {
            ExportFields.Date => m.Date.ToString(spec.DateFormat, CultureInfo.InvariantCulture),
            ExportFields.Source => m.Source,
            ExportFields.DocumentType => m.DocumentType,
            ExportFields.DocumentId => m.DocumentId.ToString(),
            ExportFields.Number => m.Number ?? string.Empty,
            ExportFields.PartyId => m.PartyId?.ToString() ?? string.Empty,
            ExportFields.PartyIdentification => m.PartyId is { } id && names.TryGetValue(id, out var p) ? p.Identification.Number : string.Empty,
            ExportFields.PartyName => m.PartyId is { } id && names.TryGetValue(id, out var p) ? p.DisplayName : string.Empty,
            ExportFields.Category => m.Category,
            ExportFields.Account => spec.Accounts.Count == 0 ? m.Category : spec.AccountOf(m.Category) ?? string.Empty,
            ExportFields.Debit => m.Debit.ToString("0.00##", number),
            ExportFields.Credit => m.Credit.ToString("0.00##", number),
            ExportFields.Currency => m.Currency,
            ExportFields.Amount => m.Amount.ToString("0.00##", number),
            ExportFields.Rate => m.Rate.ToString("0.##########", number),
            ExportFields.Description => m.Description ?? string.Empty,
            ExportFields.Constant => column.Value ?? string.Empty,
            _ => string.Empty,
        };
    }

    private static string Escape(string value, string delimiter) =>
        value.Contains(delimiter, StringComparison.Ordinal) || value.Contains('"', StringComparison.Ordinal) || value.Contains('\n', StringComparison.Ordinal)
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
}

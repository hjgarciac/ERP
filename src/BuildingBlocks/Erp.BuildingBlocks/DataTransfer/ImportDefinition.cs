using System.Data.Common;
using System.Text.RegularExpressions;
using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Tipo de un campo importable.</summary>
public enum ImportFieldKind
{
    Text = 1,
    Whole = 2,
    Number = 3,
    Date = 4,
    Boolean = 5,

    /// <summary>Uno de <see cref="ImportField.Choices"/>, sin distinguir mayúsculas.</summary>
    Choice = 6,
}

/// <summary>
/// Columna de un archivo de importación (o una opción del trabajo). <see cref="Name"/> es el título de la columna en la
/// plantilla y es contrato: no se cambia una vez publicada.
/// </summary>
public sealed partial record ImportField
{
    private ImportField(string name, ImportFieldKind kind)
    {
        if (name is null || !NamePattern().IsMatch(name))
        {
            throw new ArgumentException($"Campo '{name}' inválido: use snake_case (a-z, 0-9, _).", nameof(name));
        }

        (Name, Kind) = (name, kind);
    }

    public string Name { get; }

    public ImportFieldKind Kind { get; }

    public bool Required { get; init; }

    /// <summary>Solo texto.</summary>
    public int MaxLength { get; init; } = 200;

    /// <summary>Solo <see cref="ImportFieldKind.Choice"/>: valores admitidos, tal como se guardan.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Números: extremos admitidos.</summary>
    public decimal? Minimum { get; init; }

    public decimal? Maximum { get; init; }

    /// <summary>Decimales: cuántos admite como máximo (los de la columna de la base).</summary>
    public int? Scale { get; init; }

    /// <summary>Valor de ejemplo para la hoja de instrucciones.</summary>
    public string? Example { get; init; }

    public static ImportField Text(string name, int maxLength, bool required = false) =>
        new(name, ImportFieldKind.Text) { MaxLength = maxLength, Required = required };

    public static ImportField Whole(string name, bool required = false, int? minimum = null, int? maximum = null) =>
        new(name, ImportFieldKind.Whole) { Required = required, Minimum = minimum, Maximum = maximum };

    public static ImportField Number(string name, int scale, bool required = false, decimal? minimum = null, decimal? maximum = null) =>
        new(name, ImportFieldKind.Number) { Required = required, Scale = scale, Minimum = minimum, Maximum = maximum };

    public static ImportField Date(string name, bool required = false) => new(name, ImportFieldKind.Date) { Required = required };

    public static ImportField Boolean(string name, bool required = false) => new(name, ImportFieldKind.Boolean) { Required = required };

    public static ImportField Choice(string name, IReadOnlyList<string> choices, bool required = false)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return choices.Count == 0
            ? throw new ArgumentException("Indique al menos un valor.", nameof(choices))
            : new ImportField(name, ImportFieldKind.Choice) { Choices = choices, Required = required };
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}

/// <summary>
/// Qué se puede importar y cómo: lo declara el módulo dueño de los datos con
/// <see cref="DataTransferServiceCollectionExtensions.AddImport{THandler}"/>. La plantilla, la validación de tipos, el mapeo de
/// columnas, el reporte de errores y la carga por lotes salen de aquí; las reglas de negocio las pone el handler.
/// </summary>
public sealed partial record ImportDefinition
{
    public ImportDefinition(string key, string permission, IReadOnlyList<ImportField> fields)
    {
        if (key is null || !KeyPattern().IsMatch(key))
        {
            throw new ArgumentException($"Importación '{key}' inválida: debe ser modulo.entidad en snake_case.", nameof(key));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(permission);
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Count == 0 || fields.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != fields.Count)
        {
            throw new ArgumentException("Los campos no pueden repetirse ni faltar.", nameof(fields));
        }

        (Key, Permission, Fields) = (key, permission, fields);
    }

    /// <summary><c>modulo.entidad</c>; es contrato: lo usan las rutas, los trabajos y los mapeos guardados.</summary>
    public string Key { get; }

    public string Module => Key[..Key.IndexOf('.', StringComparison.Ordinal)];

    /// <summary>Hace falta en algún alcance para importar; el handler revisa el alcance de cada fila.</summary>
    public string Permission { get; }

    public IReadOnlyList<ImportField> Fields { get; }

    /// <summary>Datos del trabajo entero que el usuario indica al validar (p. ej. la fecha de corte).</summary>
    public IReadOnlyList<ImportField> Options { get; init; } = [];

    /// <summary>Campos que no se pueden repetir en el archivo (p. ej. el SKU).</summary>
    public IReadOnlyList<string> KeyFields { get; init; } = [];

    /// <summary>Si se puede confirmar con filas erradas, que se omiten. Los saldos iniciales no: deben cuadrar enteros.</summary>
    public bool AllowPartial { get; init; } = true;

    /// <summary>Filas por lote: cada uno se valida y se guarda en una transacción.</summary>
    public int BatchSize { get; init; } = 500;

    public string NameKey => $"imports.{Key}";

    public string FieldNameKey(string field) => $"imports.{Key}.{field}";

    public string FieldHelpKey(string field) => $"imports.{Key}.{field}_help";

    public ImportField? Find(string name) => Fields.FirstOrDefault(f => f.Name == name);

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}

/// <summary>Un problema de un archivo: fila (0 = del trabajo entero: mapeo u opciones), campo y error.</summary>
/// <param name="Value">Lo que traía la celda, recortado.</param>
public sealed record ImportIssue(int Row, string? Field, Error Error, string? Value);

/// <summary>Fila ya leída, con sus valores convertidos al tipo de cada campo.</summary>
public sealed class ImportRow
{
    public const int MaxValueLength = 300;

    private readonly Dictionary<string, object?> _values;
    private readonly Dictionary<string, string?> _raw;
    private readonly List<ImportIssue> _errors = [];

    internal ImportRow(int number, Dictionary<string, object?> values, Dictionary<string, string?> raw)
    {
        Number = number;
        _values = values;
        _raw = raw;
    }

    /// <summary>Fila del archivo, la misma que ve el usuario en su hoja de cálculo (la 1 es la de títulos).</summary>
    public int Number { get; }

    public IReadOnlyList<ImportIssue> Errors => _errors;

    /// <summary>Se omite sin más: ya se reportó al validar y el usuario confirmó sin ella.</summary>
    public bool IsSkipped { get; private set; }

    public bool IsValid => !IsSkipped && _errors.Count == 0;

    public string? Text(string field) => (string?)Get(field);

    public decimal? DecimalValue(string field) => (decimal?)Get(field);

    public int? WholeValue(string field) => (int?)Get(field);

    public DateOnly? Date(string field) => (DateOnly?)Get(field);

    public bool? Boolean(string field) => (bool?)Get(field);

    /// <summary>Lo que traía la celda, antes de convertirlo.</summary>
    public string? Raw(string field) => _raw.GetValueOrDefault(field);

    /// <summary>Anota un error de la fila; <paramref name="field"/> <c>null</c> = de la fila entera.</summary>
    public void AddError(string? field, Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _errors.Add(new ImportIssue(Number, field, error, Trim(field is null ? null : Raw(field))));
    }

    internal void Skip() => IsSkipped = true;

    internal static string? Trim(string? value) => value is { Length: > MaxValueLength } ? value[..MaxValueLength] : value;

    private object? Get(string field) =>
        _values.TryGetValue(field, out var value) ? value : throw new ArgumentException($"El campo '{field}' no existe.", nameof(field));
}

/// <summary>Filas que se validan y se guardan juntas.</summary>
public sealed class ImportBatch
{
    internal ImportBatch(Guid jobId, int index, IReadOnlyList<ImportRow> rows, ImportRow options, bool isApplying)
    {
        (JobId, Index, Rows, Options, IsApplying) = (jobId, index, rows, options, isApplying);

        // Determinista: si el lote se repite tras un fallo, los documentos que genere tienen el mismo id.
        Id = DeterministicGuid.Create(jobId, index);
    }

    public Guid JobId { get; }

    /// <summary>Desde 0, en el orden del archivo.</summary>
    public int Index { get; }

    public Guid Id { get; }

    /// <summary>Id estable de una fila del lote, para el documento que genere: es el mismo si el lote se repite.</summary>
    public Guid RowId(ImportRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return DeterministicGuid.Create(Id, row.Number);
    }

    public IReadOnlyList<ImportRow> Rows { get; }

    /// <summary>Opciones del trabajo, ya convertidas (fila 0).</summary>
    public ImportRow Options { get; }

    /// <summary>En la carga (no en la simulación).</summary>
    public bool IsApplying { get; }

    public IEnumerable<ImportRow> ValidRows => Rows.Where(r => r.IsValid);
}

/// <summary>
/// Reglas de negocio y escritura de una importación. Se crea en el alcance del tenant y del usuario que pidió el trabajo.
/// </summary>
public interface IImportHandler
{
    /// <summary>Revisa las filas válidas hasta ahora contra la base y las reglas, y anota sus errores. NUNCA escribe.</summary>
    Task ValidateAsync(ImportBatch batch, CancellationToken cancellationToken);

    /// <summary>
    /// Guarda las filas válidas (tras <see cref="ValidateAsync"/>) en UNA transacción del módulo y, dentro de ella, antes de
    /// confirmar, llama a <see cref="IImportCommit.CompleteAsync"/>. Si eso lanza, el lote ya se guardó (o el trabajo se canceló):
    /// deje que la excepción revierta la transacción. Una fila que falla aquí se anota con <see cref="ImportRow.AddError"/>.
    /// </summary>
    Task ApplyAsync(ImportBatch batch, IImportCommit commit, CancellationToken cancellationToken);
}

/// <summary>Avance del trabajo, guardado en la misma transacción que los datos del lote: así se retoma sin repetir.</summary>
public interface IImportCommit
{
    Task CompleteAsync(DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Otro proceso ya guardó este lote, o el trabajo se canceló: hay que revertir.</summary>
public sealed class ImportBatchSupersededException()
    : InvalidOperationException("El lote ya se guardó o el trabajo dejó de estar en curso.");

internal static class DeterministicGuid
{
    public static Guid Create(Guid scope, int index)
    {
        Span<byte> input = stackalloc byte[20];
        scope.TryWriteBytes(input);
        BitConverter.TryWriteBytes(input[16..], index);
        Span<byte> hash = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(input, hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16]);
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Errores de importación y exportación. Sus códigos son contrato público.</summary>
public static class DataTransferErrors
{
    public static readonly Error Required = Error.Validation("imports.value.required", "El campo es obligatorio.");

    public static readonly Error TooLong = Error.Validation("imports.value.too_long", "El texto es más largo de lo permitido.");

    public static readonly Error IntegerInvalid = Error.Validation("imports.value.integer_invalid", "Debe ser un número entero.");

    public static readonly Error DecimalInvalid = Error.Validation(
        "imports.value.decimal_invalid", "Debe ser un número con el separador decimal elegido y sin separador de miles.");

    public static readonly Error TooManyDecimals = Error.Validation("imports.value.too_many_decimals", "El número tiene demasiados decimales.");

    public static readonly Error OutOfRange = Error.Validation("imports.value.out_of_range", "El número está fuera del rango admitido.");

    public static readonly Error DateInvalid = Error.Validation(
        "imports.value.date_invalid", "Debe ser una fecha AAAA-MM-DD o DD/MM/AAAA, o una celda con formato de fecha.");

    public static readonly Error BooleanInvalid = Error.Validation("imports.value.boolean_invalid", "Debe ser SI o NO.");

    public static readonly Error ChoiceInvalid = Error.Validation("imports.value.choice_invalid", "No es uno de los valores admitidos.");

    public static readonly Error RowRejected = Error.Conflict("imports.row.rejected", "La base de datos rechazó la fila.");

    public static readonly Error Duplicated = Error.Validation(
        "imports.row.duplicated", "Otra fila del archivo tiene los mismos valores en las columnas clave.");

    public static readonly Error ColumnMissing = Error.Validation(
        "imports.mapping.column_missing", "Falta la columna de un campo obligatorio.");

    public static readonly Error ColumnUnknown = Error.Validation(
        "imports.mapping.column_unknown", "El mapeo usa una columna que el archivo no tiene.");

    public static readonly Error FieldUnknown = Error.Validation("imports.mapping.field_unknown", "El mapeo usa un campo que no existe.");

    public static readonly Error FileEmpty = Error.Validation("imports.file.empty", "El archivo no tiene títulos ni filas.");

    public static readonly Error FileUnreadable = Error.Validation(
        "imports.file.unreadable", "No se pudo leer el archivo: use la plantilla en xlsx o un CSV en UTF-8.");

    public static readonly Error FileTooLarge = Error.Validation("imports.file.too_large", "El archivo supera el tamaño máximo.");

    public static readonly Error FileFormat = Error.Validation("imports.file.format", "Solo se admiten archivos .xlsx y .csv.");

    public static readonly Error TooManyRows = Error.Validation("imports.file.too_many_rows", "El archivo supera el número máximo de filas.");

    public static readonly Error DefinitionNotFound = Error.NotFound("imports.definition.not_found", "Esa importación no existe.");

    public static readonly Error JobNotFound = Error.NotFound("imports.job.not_found", "El trabajo no existe.");

    public static readonly Error JobState = Error.Conflict(
        "imports.job.state_invalid", "El trabajo no está en un estado que permita esta acción.");

    public static readonly Error HasErrors = Error.Validation(
        "imports.job.has_errors", "La validación encontró errores: corríjalos o, si la importación lo permite, omita esas filas.");

    public static readonly Error Failed = new("imports.job.failed", "El trabajo falló varias veces. Revise el archivo o contacte a soporte.");

    public static readonly Error MappingNameInvalid = Error.Validation("imports.mapping.name_invalid", "El nombre del mapeo es obligatorio.");

    public static readonly Error MappingNotFound = Error.NotFound("imports.mapping.not_found", "El mapeo no existe.");

    public static readonly Error OptionsInvalid = Error.Validation("imports.options.invalid", "Las opciones no son válidas.");

    public static readonly Error ListNotFound = Error.NotFound("exports.list.not_found", "Esa lista no se puede exportar.");

    public static readonly Error ExportNotFound = Error.NotFound("exports.job.not_found", "La exportación no existe.");

    public static readonly Error ExportNotReady = Error.Conflict("exports.job.not_ready", "La exportación aún no termina.");

    public static readonly Error FormatInvalid = Error.Validation("exports.format.invalid", "El formato debe ser csv o xlsx.");
}

/// <summary>Lo que trae una celda: el texto y cómo lo guardó la hoja de cálculo.</summary>
public enum CellKind
{
    /// <summary>Texto, o cualquier cosa de un CSV.</summary>
    Text = 0,

    /// <summary>Número de xlsx, en formato invariante.</summary>
    Number = 1,

    /// <summary>Fecha de xlsx, como AAAA-MM-DD.</summary>
    Date = 2,

    /// <summary>Verdadero/falso de xlsx: <c>true</c> o <c>false</c>.</summary>
    Boolean = 3,
}

public readonly record struct TableCell(string? Text, CellKind Kind = CellKind.Text)
{
    public static readonly TableCell Empty = new(null);
}

/// <summary>
/// Convierte el texto de una celda al tipo del campo. El separador decimal de lo que no es un número de xlsx lo elige quien
/// carga el archivo: adivinarlo convertiría 1.234 en mil doscientos treinta y cuatro o en uno con algo sin que nadie lo note.
/// </summary>
public static partial class ImportValueParser
{
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"];

    private static readonly Dictionary<string, bool> Booleans = new(StringComparer.OrdinalIgnoreCase)
    {
        ["true"] = true, ["false"] = false, ["si"] = true, ["sí"] = true, ["s"] = true, ["no"] = false, ["n"] = false,
        ["1"] = true, ["0"] = false, ["x"] = true, ["yes"] = true, ["y"] = true, ["verdadero"] = true, ["falso"] = false,
    };

    /// <returns>El valor (o <c>null</c> si la celda está vacía) o el error.</returns>
    public static Result<object?> Parse(ImportField field, TableCell cell, char decimalSeparator)
    {
        ArgumentNullException.ThrowIfNull(field);
        var text = cell.Text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return field.Required ? Result.Failure<object?>(DataTransferErrors.Required) : Result.Success<object?>(null);
        }

        return field.Kind switch
        {
            ImportFieldKind.Text => text.Length <= field.MaxLength
                ? Result.Success<object?>(text)
                : Result.Failure<object?>(DataTransferErrors.TooLong.With("max", field.MaxLength)),
            ImportFieldKind.Whole => ParseInteger(field, text, cell.Kind),
            ImportFieldKind.Number => ParseDecimal(field, text, cell.Kind, decimalSeparator),
            ImportFieldKind.Date => ParseDate(text, cell.Kind),
            ImportFieldKind.Boolean => Booleans.TryGetValue(text, out var flag)
                ? Result.Success<object?>(flag)
                : Result.Failure<object?>(DataTransferErrors.BooleanInvalid),
            ImportFieldKind.Choice => field.Choices.FirstOrDefault(c => string.Equals(c, text, StringComparison.OrdinalIgnoreCase)) is { } choice
                ? Result.Success<object?>(choice)
                : Result.Failure<object?>(DataTransferErrors.ChoiceInvalid.With("options", string.Join(", ", field.Choices))),
            _ => throw new InvalidOperationException($"Tipo de campo {field.Kind} sin conversión."),
        };
    }

    private static Result<object?> ParseInteger(ImportField field, string text, CellKind kind)
    {
        var number = ParseNumber(text, kind, '.');
        if (number is not { } value || value != decimal.Truncate(value) || value is > int.MaxValue or < int.MinValue)
        {
            return Result.Failure<object?>(DataTransferErrors.IntegerInvalid);
        }

        return InRange(field, value) ? Result.Success<object?>((int)value) : OutOfRange(field);
    }

    private static Result<object?> ParseDecimal(ImportField field, string text, CellKind kind, char decimalSeparator)
    {
        if (ParseNumber(text, kind, decimalSeparator) is not { } value)
        {
            return Result.Failure<object?>(DataTransferErrors.DecimalInvalid);
        }

        // Un número de xlsx trae ruido binario (0,1 + 0,2): se redondea a la escala solo si el sobrante es de ese ruido.
        if (field.Scale is { } scale && value.Scale > scale)
        {
            var rounded = Math.Round(value, scale, MidpointRounding.AwayFromZero);
            if (kind != CellKind.Number || Math.Abs(rounded - value) > 0.0000000001m)
            {
                return Result.Failure<object?>(DataTransferErrors.TooManyDecimals.With("max", scale));
            }

            value = rounded;
        }

        return InRange(field, value) ? Result.Success<object?>(value) : OutOfRange(field);
    }

    private static decimal? ParseNumber(string text, CellKind kind, char decimalSeparator)
    {
        if (kind == CellKind.Number)
        {
            return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        // Sin el otro separador: así «1.234,5» es un error y no otro número. Con más de 28 dígitos, decimal redondearía.
        var other = decimalSeparator == ',' ? '.' : ',';
        if (text.Contains(other, StringComparison.Ordinal))
        {
            return null;
        }

        var normalized = text.Replace(decimalSeparator, '.');
        return normalized.Length <= 30 && NumberPattern().IsMatch(normalized) &&
               decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static Result<object?> ParseDate(string text, CellKind kind)
    {
        if (kind == CellKind.Number &&
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is >= 1 and < 2958466)
        {
            return Result.Success<object?>(DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial))));
        }

        return DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? Result.Success<object?>(date)
            : Result.Failure<object?>(DataTransferErrors.DateInvalid);
    }

    private static bool InRange(ImportField field, decimal value) =>
        (field.Minimum is not { } min || value >= min) && (field.Maximum is not { } max || value <= max);

    private static Result<object?> OutOfRange(ImportField field) =>
        Result.Failure<object?>(DataTransferErrors.OutOfRange
            .With("min", field.Minimum?.ToString(CultureInfo.InvariantCulture))
            .With("max", field.Maximum?.ToString(CultureInfo.InvariantCulture)));

    [GeneratedRegex("^-?[0-9]+(\\.[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
}

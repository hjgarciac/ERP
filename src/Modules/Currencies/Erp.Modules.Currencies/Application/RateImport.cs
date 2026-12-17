using System.Globalization;
using System.Text.RegularExpressions;
using Erp.Modules.Currencies.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Currencies.Application;

/// <summary>Error de una línea del archivo; la primera es la 1, con los títulos.</summary>
internal sealed record ImportError(int Line, Error Error);

/// <summary>Resultado de cargar un archivo.</summary>
/// <param name="Created">Tasas nuevas.</param>
/// <param name="Unchanged">Ya estaban registradas con el mismo valor.</param>
/// <param name="Errors">Con alguno no se guarda nada.</param>
internal sealed record ImportResult(int Created, int Unchanged, IReadOnlyList<ImportError> Errors);

internal static class ImportErrors
{
    public static readonly Error HeaderInvalid = Error.Validation(
        "currencies.import.header_invalid", "La primera línea debe tener las columnas from, to, type, date, time y rate.");

    public static readonly Error Empty = Error.Validation("currencies.import.empty", "El archivo no tiene ninguna tasa.");

    public static readonly Error TooManyRows = Error.Validation(
        "currencies.import.too_many_rows", $"El archivo tiene más de {RateCsv.MaxRows} tasas. Divídalo.");

    public static readonly Error ColumnsInvalid = Error.Validation(
        "currencies.import.columns_invalid", "La línea no tiene las mismas columnas que los títulos.");

    public static readonly Error DateInvalid = Error.Validation("currencies.import.date_invalid", "La fecha debe ser AAAA-MM-DD.");

    public static readonly Error TimeInvalid = Error.Validation("currencies.import.time_invalid", "La hora debe ser HH:MM o HH:MM:SS.");

    public static readonly Error NumberInvalid = Error.Validation(
        "currencies.import.number_invalid", "La tasa no es un número con el separador decimal elegido, sin separador de miles.");

    public static readonly Error Duplicated = Error.Validation(
        "currencies.import.duplicated", "El archivo repite las monedas, el tipo, la fecha y la hora de otra línea.");
}

internal sealed record CsvRate(int Line, RateSlot Slot, decimal Rate);

/// <summary>
/// Lee un CSV de tasas. El separador decimal lo elige quien lo carga: adivinarlo convertiría 1.234 en mil doscientos treinta y
/// cuatro o en uno con algo sin que nadie lo note.
/// </summary>
internal static partial class RateCsv
{
    public const int MaxRows = 5000;

    private static readonly string[] Columns = ["from", "to", "type", "date", "time", "rate"];

    public static (IReadOnlyList<CsvRate> Rates, IReadOnlyList<ImportError> Errors) Read(string content, char decimalSeparator)
    {
        var lines = content.TrimStart('﻿').ReplaceLineEndings("\n").Split('\n');
        var delimiter = lines[0].Contains(';', StringComparison.Ordinal) ? ';' : ',';
        var header = Split(lines[0], delimiter).Select(c => c.ToLowerInvariant()).ToList();
        if (header.Count != Columns.Length || !header.ToHashSet(StringComparer.Ordinal).SetEquals(Columns))
        {
            return ([], [new ImportError(1, ImportErrors.HeaderInvalid)]);
        }

        var rows = lines.Select((text, i) => (Text: text, Line: i + 1)).Skip(1).Where(l => l.Text.Trim().Length > 0).ToList();
        if (rows.Count is 0 or > MaxRows)
        {
            return ([], [new ImportError(1, rows.Count == 0 ? ImportErrors.Empty : ImportErrors.TooManyRows)]);
        }

        var order = Columns.Select(c => header.IndexOf(c)).ToArray();
        var rates = new List<CsvRate>();
        var errors = new List<ImportError>();
        var slots = new HashSet<RateSlot>();
        foreach (var (text, line) in rows)
        {
            var cells = Split(text, delimiter);
            var row = cells.Count == Columns.Length
                ? Parse([.. order.Select(i => cells[i])], decimalSeparator)
                : Result.Failure<(RateSlot Slot, decimal Rate)>(ImportErrors.ColumnsInvalid);
            if (row.IsFailure)
            {
                errors.Add(new ImportError(line, row.Error));
            }
            else if (!slots.Add(row.Value.Slot))
            {
                errors.Add(new ImportError(line, ImportErrors.Duplicated));
            }
            else
            {
                rates.Add(new CsvRate(line, row.Value.Slot, row.Value.Rate));
            }
        }

        return (rates, errors);
    }

    private static Result<(RateSlot Slot, decimal Rate)> Parse(string[] cells, char decimalSeparator)
    {
        if (!DateOnly.TryParseExact(cells[3], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return Result.Failure<(RateSlot, decimal)>(ImportErrors.DateInvalid);
        }

        var time = TimeOnly.MinValue;
        if (cells[4].Length > 0 &&
            !TimeOnly.TryParseExact(cells[4], ["HH:mm", "H:mm", "HH:mm:ss", "H:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
        {
            return Result.Failure<(RateSlot, decimal)>(ImportErrors.TimeInvalid);
        }

        // Sin el otro separador: así «1.234,5» es un error y no otro número. Con más de 28 dígitos, decimal redondearía.
        var other = decimalSeparator == ',' ? '.' : ',';
        var number = cells[5].Contains(other, StringComparison.Ordinal) ? string.Empty : cells[5].Replace(decimalSeparator, '.');
        if (number.Length > 28 || !NumberPattern().IsMatch(number))
        {
            return Result.Failure<(RateSlot, decimal)>(ImportErrors.NumberInvalid);
        }

        return Result.Success((
            new RateSlot(cells[0].ToUpperInvariant(), cells[1].ToUpperInvariant(), cells[2].ToLowerInvariant(), date, time),
            decimal.Parse(number, CultureInfo.InvariantCulture)));
    }

    /// <summary>Las comillas solo rodean una celda entera, que es lo que escriben las hojas de cálculo.</summary>
    private static List<string> Split(string line, char delimiter)
    {
        var cells = new List<string>();
        var start = 0;
        var quoted = false;
        for (var i = 0; i <= line.Length; i++)
        {
            if (i < line.Length && line[i] == '"')
            {
                quoted = !quoted;
            }
            else if (i == line.Length || (line[i] == delimiter && !quoted))
            {
                cells.Add(line[start..i].Trim().Trim('"').Trim());
                start = i + 1;
            }
        }

        return cells;
    }

    [GeneratedRegex("^[0-9]+(\\.[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
}

/// <summary>Carga un archivo de tasas: todo o nada.</summary>
internal sealed class RateImport(IExchangeRateRepository rates, ExchangeRateAdministration administration)
{
    /// <summary>Comprueba el archivo y, si no tiene errores y no es una prueba, guarda sus tasas.</summary>
    /// <param name="content">Texto del archivo.</param>
    /// <param name="decimalSeparator">«.» o «,».</param>
    /// <param name="dryRun">Solo comprueba.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public Task<ImportResult> RunAsync(string content, char decimalSeparator, bool dryRun, CancellationToken cancellationToken)
    {
        var (rows, readErrors) = RateCsv.Read(content, decimalSeparator);
        return rates.ExecuteExclusivelyAsync(
            async ct =>
            {
                var errors = new List<ImportError>(readErrors);
                var accepted = new List<ExchangeRate>();
                var unchanged = 0;
                if (rows.Count > 0)
                {
                    var rules = await administration.LoadRulesAsync(ct);
                    var current = (await rates.ListCurrentAsync(rows.Min(r => r.Slot.ValueDate), rows.Max(r => r.Slot.ValueDate), ct))
                        .ToDictionary(r => r.Slot);
                    foreach (var row in rows)
                    {
                        var existing = current.GetValueOrDefault(row.Slot);
                        if (existing is { IsVoid: false } && existing.Rate == row.Rate)
                        {
                            unchanged++;
                        }
                        else if (rules.Check(row.Slot) is { } error)
                        {
                            errors.Add(new ImportError(row.Line, error));
                        }
                        else
                        {
                            var created = ExchangeRate.Register(row.Slot, row.Rate, null, existing);
                            if (created.IsSuccess)
                            {
                                accepted.Add(created.Value);
                            }
                            else
                            {
                                errors.Add(new ImportError(row.Line, created.Error));
                            }
                        }
                    }
                }

                if (errors.Count == 0 && !dryRun)
                {
                    accepted.ForEach(rates.Add);
                    await rates.SaveChangesAsync(ct);
                }

                return new ImportResult(accepted.Count, unchanged, [.. errors.OrderBy(e => e.Line)]);
            },
            cancellationToken);
    }
}

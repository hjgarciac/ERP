using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Erp.BuildingBlocks.DataTransfer;

public enum TableFormat
{
    Csv = 1,
    Xlsx = 2,
}

/// <summary>
/// Lee un archivo fila por fila, sin cargarlo entero: solo la fila actual (y, en xlsx, la tabla de textos compartidos) está
/// en memoria. La primera fila con algo es la de títulos; las filas vacías se saltan pero cuentan en la numeración.
/// </summary>
public abstract class TableReader : IDisposable
{
    /// <summary>Más columnas que estas no tiene ninguna plantilla: es otro archivo.</summary>
    public const int MaxColumns = 200;

    public IReadOnlyList<string> Header { get; protected set; } = [];

    /// <summary>Número de la fila actual tal como lo ve el usuario (en un CSV, el número de registro).</summary>
    public int RowNumber { get; protected set; }

    public IReadOnlyList<TableCell> Cells { get; protected set; } = [];

    public static TableFormat? FormatOf(string fileName) => Path.GetExtension(fileName ?? string.Empty).ToUpperInvariant() switch
    {
        ".CSV" or ".TXT" => TableFormat.Csv,
        ".XLSX" => TableFormat.Xlsx,
        _ => null,
    };

    /// <summary>Abre el archivo y lee los títulos. Lanza <see cref="InvalidDataException"/> si no se entiende.</summary>
    public static TableReader Open(string path, TableFormat format)
    {
        TableReader reader = format == TableFormat.Xlsx ? new XlsxTableReader(path) : new CsvTableReader(path);
        try
        {
            reader.ReadHeader();
            return reader;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    /// <summary>Avanza a la siguiente fila con algo. <c>false</c> al final.</summary>
    public abstract bool Read();

    public TableCell CellAt(int column) => column >= 0 && column < Cells.Count ? Cells[column] : TableCell.Empty;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected abstract void Dispose(bool disposing);

    private void ReadHeader()
    {
        if (!Read())
        {
            throw new InvalidDataException("El archivo no tiene títulos.");
        }

        var header = Cells.Select(c => c.Text?.Trim() ?? string.Empty).ToList();
        while (header.Count > 0 && header[^1].Length == 0)
        {
            header.RemoveAt(header.Count - 1);
        }

        if (header.Count == 0 || header.Count > MaxColumns)
        {
            throw new InvalidDataException("Los títulos no son válidos.");
        }

        Header = header;
    }
}

/// <summary>
/// CSV (RFC 4180): comillas dobles, saltos de línea dentro de comillas, separador «,», «;» o tabulador según la línea de
/// títulos. UTF-8 (con o sin BOM); si no lo es, se lee como Latin-1, que es lo que guarda Excel en Windows.
/// </summary>
internal sealed class CsvTableReader : TableReader
{
    private readonly StreamReader _reader;
    private readonly StringBuilder _cell = new();
    private readonly char _delimiter;
    private int _record;

    public CsvTableReader(string path)
    {
        var encoding = IsUtf8(path) ? new UTF8Encoding(false) : Encoding.Latin1;
        _delimiter = DetectDelimiter(path, encoding);
        _reader = new StreamReader(path, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 64 * 1024);
    }

    public override bool Read()
    {
        while (true)
        {
            if (_reader.Peek() < 0)
            {
                return false;
            }

            _record++;
            var cells = ReadRecord();
            if (cells.Exists(c => c.Text is { Length: > 0 }))
            {
                RowNumber = _record;
                Cells = cells;
                return true;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _reader.Dispose();
        }
    }

    private static bool IsUtf8(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[64 * 1024];
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);

        // Un carácter partido al final del bloque no cuenta como error.
        var end = read;
        while (end > 0 && read - end < 4 && (buffer[end - 1] & 0xC0) == 0x80)
        {
            end--;
        }

        if (end > 0 && buffer[end - 1] >= 0xC0)
        {
            end--;
        }

        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(buffer, 0, read == buffer.Length ? end : read);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>El separador que más aparece fuera de comillas en la primera línea.</summary>
    private static char DetectDelimiter(string path, Encoding encoding)
    {
        var counts = new Dictionary<char, int> { [','] = 0, [';'] = 0, ['\t'] = 0 };
        using var reader = new StreamReader(path, encoding, detectEncodingFromByteOrderMarks: true);
        var quoted = false;
        for (var i = 0; i < 64 * 1024; i++)
        {
            var next = reader.Read();
            if (next < 0 || (!quoted && next is '\n' or '\r'))
            {
                break;
            }

            var c = (char)next;
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && counts.TryGetValue(c, out var count))
            {
                counts[c] = count + 1;
            }
        }

        return counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key == ',' ? 0 : 1).First().Key;
    }

    private List<TableCell> ReadRecord()
    {
        var cells = new List<TableCell>();
        _cell.Clear();
        var quoted = false;
        var wasQuoted = false;
        while (true)
        {
            var next = _reader.Read();
            if (next < 0)
            {
                cells.Add(Cell(wasQuoted));
                return cells;
            }

            var c = (char)next;
            if (quoted)
            {
                if (c != '"')
                {
                    _cell.Append(c);
                }
                else if (_reader.Peek() == '"')
                {
                    _cell.Append('"');
                    _reader.Read();
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"' && _cell.ToString().Trim().Length == 0)
            {
                _cell.Clear();
                quoted = wasQuoted = true;
            }
            else if (c == _delimiter)
            {
                cells.Add(Cell(wasQuoted));
                _cell.Clear();
                wasQuoted = false;
                if (cells.Count > MaxColumns * 5)
                {
                    throw new InvalidDataException("Demasiadas columnas.");
                }
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && _reader.Peek() == '\n')
                {
                    _reader.Read();
                }

                cells.Add(Cell(wasQuoted));
                return cells;
            }
            else
            {
                _cell.Append(c);
            }

            if (_cell.Length > 100_000)
            {
                throw new InvalidDataException("Una celda es demasiado larga.");
            }
        }
    }

    private TableCell Cell(bool wasQuoted)
    {
        var text = wasQuoted ? _cell.ToString() : _cell.ToString().Trim();
        return new TableCell(text.Length == 0 ? null : text);
    }
}

/// <summary>
/// xlsx leído con SAX (<see cref="OpenXmlReader"/>): la primera hoja del libro, fila por fila. Los textos compartidos se
/// cargan una vez; las fechas se reconocen por el formato de la celda.
/// </summary>
internal sealed class XlsxTableReader : TableReader
{
    private readonly SpreadsheetDocument _document;
    private readonly OpenXmlReader _reader;
    private readonly List<string> _sharedStrings = [];
    private readonly bool[] _dateStyles;

    public XlsxTableReader(string path)
    {
        try
        {
            _document = SpreadsheetDocument.Open(path, false);
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or IOException or InvalidOperationException or System.Xml.XmlException)
        {
            throw new InvalidDataException("No es un xlsx válido.", ex);
        }

        var workbook = _document.WorkbookPart ?? throw new InvalidDataException("El xlsx no tiene libro.");
        var firstSheet = workbook.Workbook?.Sheets?.Elements<Sheet>().FirstOrDefault()
            ?? throw new InvalidDataException("El xlsx no tiene hojas.");
        var part = workbook.GetPartById(firstSheet.Id!.Value!) as WorksheetPart
            ?? throw new InvalidDataException("La primera hoja no es una hoja de datos.");
        LoadSharedStrings(workbook.SharedStringTablePart);
        _dateStyles = DateStyles(workbook.WorkbookStylesPart?.Stylesheet);
        _reader = OpenXmlReader.Create(part);
    }

    public override bool Read()
    {
        while (_reader.Read())
        {
            if (_reader.ElementType != typeof(Row) || !_reader.IsStartElement)
            {
                continue;
            }

            var row = (Row)_reader.LoadCurrentElement()!;
            var number = (int)(row.RowIndex?.Value ?? (uint)(RowNumber + 1));
            var cells = new List<TableCell>();
            var next = 0;
            foreach (var cell in row.Elements<Cell>())
            {
                var column = cell.CellReference?.Value is { } reference ? ColumnIndex(reference) : next;
                if (column >= MaxColumns * 5)
                {
                    break;
                }

                while (cells.Count < column)
                {
                    cells.Add(TableCell.Empty);
                }

                cells.Add(Read(cell));
                next = column + 1;
            }

            RowNumber = number;
            if (cells.Exists(c => c.Text is { Length: > 0 }))
            {
                Cells = cells;
                return true;
            }
        }

        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _reader.Dispose();
            _document.Dispose();
        }
    }

    private static int ColumnIndex(string reference)
    {
        var index = 0;
        foreach (var c in reference)
        {
            if (c is < 'A' or > 'Z')
            {
                break;
            }

            index = (index * 26) + (c - 'A' + 1);
        }

        return index - 1;
    }

    private static bool[] DateStyles(Stylesheet? styles)
    {
        if (styles?.CellFormats is not { } formats)
        {
            return [];
        }

        var custom = styles.NumberingFormats?.Elements<NumberingFormat>()
            .Where(f => f.NumberFormatId is not null)
            .ToDictionary(f => f.NumberFormatId!.Value, f => IsDateFormat(f.FormatCode?.Value)) ?? [];
        return
        [
            .. formats.Elements<CellFormat>().Select(f => f.NumberFormatId?.Value is { } id &&
                (id is (>= 14 and <= 22) or (>= 45 and <= 47) || custom.GetValueOrDefault(id))),
        ];
    }

    /// <summary>Un formato con día o año (fuera de textos entre comillas y de corchetes) es de fecha.</summary>
    private static bool IsDateFormat(string? code)
    {
        if (code is null)
        {
            return false;
        }

        var inQuotes = false;
        var inBrackets = false;
        foreach (var c in code)
        {
            switch (c)
            {
                case '"':
                    inQuotes = !inQuotes;
                    break;
                case '[' when !inQuotes:
                    inBrackets = true;
                    break;
                case ']' when !inQuotes:
                    inBrackets = false;
                    break;
                case 'd' or 'D' or 'y' or 'Y' when !inQuotes && !inBrackets:
                    return true;
            }
        }

        return false;
    }

    private void LoadSharedStrings(SharedStringTablePart? part)
    {
        if (part is null)
        {
            return;
        }

        using var reader = OpenXmlReader.Create(part);
        var text = new StringBuilder();
        var inItem = false;
        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem))
            {
                if (reader.IsStartElement)
                {
                    inItem = true;
                    text.Clear();
                }
                else
                {
                    inItem = false;
                    _sharedStrings.Add(text.ToString());
                }
            }
            else if (inItem && reader.ElementType == typeof(Text) && reader.IsStartElement)
            {
                // Los textos fonéticos (rPh) no forman parte del valor.
                text.Append(reader.GetText());
            }
            else if (inItem && reader.ElementType == typeof(PhoneticRun) && reader.IsStartElement)
            {
                reader.Skip();
            }
        }
    }

    private TableCell Read(Cell cell)
    {
        var raw = cell.CellValue?.Text;
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < _sharedStrings.Count
                ? new TableCell(_sharedStrings[index])
                : TableCell.Empty;
        }

        if (type == CellValues.InlineString)
        {
            return new TableCell(cell.InlineString?.InnerText);
        }

        if (type == CellValues.Boolean)
        {
            return new TableCell(raw == "1" ? "true" : "false", CellKind.Boolean);
        }

        if (type == CellValues.String || type == CellValues.Error)
        {
            return new TableCell(raw);
        }

        if (type == CellValues.Date)
        {
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)
                ? new TableCell(iso.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), CellKind.Date)
                : new TableCell(raw);
        }

        if (string.IsNullOrEmpty(raw))
        {
            return TableCell.Empty;
        }

        var style = (int)(cell.StyleIndex?.Value ?? 0);
        if (style < _dateStyles.Length && _dateStyles[style] &&
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is >= 1 and < 2958466)
        {
            return new TableCell(
                DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial))).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                CellKind.Date);
        }

        return new TableCell(raw, CellKind.Number);
    }
}

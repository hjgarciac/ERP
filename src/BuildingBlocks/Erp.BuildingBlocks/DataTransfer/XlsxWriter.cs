using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Valor de una celda al escribir.</summary>
public readonly record struct XlsxValue(object? Value, bool Bold = false)
{
    public static implicit operator XlsxValue(string? text) => new(text);

    public static XlsxValue Header(string text) => new(text, Bold: true);
}

/// <summary>Validación de datos de una columna de la plantilla.</summary>
/// <param name="Column">Desde 0.</param>
/// <param name="ListSource">Rango de la hoja de listas (<c>'listas'!$A$1:$A$9</c>) cuando los valores no caben en la fórmula.</param>
internal sealed record ColumnValidation(int Column, ImportField Field, string Title, string Help, string? ListSource);

/// <summary>
/// xlsx escrito con SAX (<see cref="OpenXmlWriter"/>): las filas van al archivo a medida que llegan, sin armar el libro en
/// memoria. Textos en línea (sin tabla compartida), para no acumularlos. Una hoja a la vez.
/// </summary>
internal sealed class XlsxStreamWriter : IDisposable
{
    internal const uint BoldStyle = 1;
    internal const uint DateStyle = 2;
    internal const uint TextStyle = 3;
    internal const uint WrapStyle = 4;
    internal const uint DecimalStyle = 5;

    private readonly SpreadsheetDocument _document;
    private readonly Sheets _sheets = new();
    private SheetWriter? _open;
    private uint _nextSheetId = 1;

    public XlsxStreamWriter(Stream output)
    {
        _document = SpreadsheetDocument.Create(output, SpreadsheetDocumentType.Workbook);
        var workbook = _document.AddWorkbookPart();
        workbook.Workbook = new Workbook();
        var styles = workbook.AddNewPart<WorkbookStylesPart>();
        styles.Stylesheet = Stylesheet();
    }

    /// <param name="name">Nombre visible (máximo 31 caracteres).</param>
    /// <param name="widths">Ancho de cada columna, en caracteres.</param>
    /// <param name="columnStyles">Estilo de cada columna (p. ej. <see cref="TextStyle"/>); 0 = general.</param>
    /// <param name="hidden">Hoja oculta (listas de valores de la plantilla).</param>
    /// <param name="freezeHeader">Fija la primera fila.</param>
    public SheetWriter AddSheet(
        string name, IReadOnlyList<double>? widths = null, IReadOnlyList<uint>? columnStyles = null, bool hidden = false, bool freezeHeader = true)
    {
        _open?.Close();
        var part = _document.WorkbookPart!.AddNewPart<WorksheetPart>();
        _sheets.Append(new Sheet
        {
            Name = name.Length > 31 ? name[..31] : name,
            SheetId = _nextSheetId++,
            Id = _document.WorkbookPart.GetIdOfPart(part),
            State = hidden ? SheetStateValues.Hidden : null,
        });
        _open = new SheetWriter(part, widths, columnStyles, freezeHeader);
        return _open;
    }

    public void Dispose()
    {
        _open?.Close();
        var workbook = _document.WorkbookPart!.Workbook!;
        workbook.Append(_sheets);
        workbook.Save();
        _document.Dispose();
    }

    private static Stylesheet Stylesheet() => new(
        new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "0.########" }) { Count = 1 },
        new Fonts(new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" }), new Font(new Bold(), new FontSize { Val = 11 }, new FontName { Val = "Calibri" })) { Count = 2 },
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
        new Borders(new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder())) { Count = 1 },
        new CellStyleFormats(new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0 }) { Count = 1 },
        new CellFormats(
            new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
            new CellFormat { NumberFormatId = 0, FontId = 1, FillId = 0, BorderId = 0, FormatId = 0, ApplyFont = true },
            new CellFormat { NumberFormatId = 14, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 49, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
            new CellFormat(new Alignment { WrapText = true, Vertical = VerticalAlignmentValues.Top })
            {
                NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyAlignment = true,
            },
            new CellFormat { NumberFormatId = 164, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true })
        { Count = 6 },
        new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1 });

    internal sealed class SheetWriter
    {
        private readonly OpenXmlWriter _writer;
        private readonly List<ColumnValidation> _validations = [];
        private uint _row;
        private bool _closed;

        internal SheetWriter(WorksheetPart part, IReadOnlyList<double>? widths, IReadOnlyList<uint>? columnStyles, bool freezeHeader)
        {
            _writer = OpenXmlWriter.Create(part);
            _writer.WriteStartElement(new Worksheet());
            if (freezeHeader)
            {
                _writer.WriteElement(new SheetViews(new SheetView(
                    new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen })
                {
                    WorkbookViewId = 0,
                }));
            }

            var count = Math.Max(widths?.Count ?? 0, columnStyles?.Count ?? 0);
            if (count > 0)
            {
                var columns = new Columns();
                for (var i = 0; i < count; i++)
                {
                    var column = new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = widths?.ElementAtOrDefault(i) is > 0 and var w ? w : 14, CustomWidth = true };
                    if (columnStyles?.ElementAtOrDefault(i) is > 0 and var style)
                    {
                        column.Style = style;
                    }

                    columns.Append(column);
                }

                _writer.WriteElement(columns);
            }

            _writer.WriteStartElement(new SheetData());
        }

        public uint RowCount => _row;

        public void WriteRow(IEnumerable<XlsxValue> values, uint? style = null)
        {
            _writer.WriteStartElement(new Row { RowIndex = ++_row });
            var column = 0;
            foreach (var value in values)
            {
                if (ToCell(value, column, style) is { } cell)
                {
                    _writer.WriteElement(cell);
                }

                column++;
            }

            _writer.WriteEndElement();
        }

        public void AddValidation(ColumnValidation validation) => _validations.Add(validation);

        public void Close()
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _writer.WriteEndElement(); // SheetData
            if (_validations.Count > 0)
            {
                var validations = new DataValidations { Count = (uint)_validations.Count };
                foreach (var validation in _validations)
                {
                    validations.Append(ToDataValidation(validation));
                }

                _writer.WriteElement(validations);
            }

            _writer.WriteEndElement(); // Worksheet
            _writer.Close();
        }

        internal static string ColumnName(int index)
        {
            var name = new StringBuilder();
            for (var n = index + 1; n > 0; n = (n - 1) / 26)
            {
                name.Insert(0, (char)('A' + ((n - 1) % 26)));
            }

            return name.ToString();
        }

        private static DataValidation ToDataValidation(ColumnValidation v)
        {
            var column = ColumnName(v.Column);
            var validation = new DataValidation
            {
                SequenceOfReferences = new ListValue<StringValue> { InnerText = $"{column}2:{column}1048576" },
                AllowBlank = !v.Field.Required,
                ShowInputMessage = true,
                ShowErrorMessage = true,
                PromptTitle = Limit(v.Title, 32),
                Prompt = Limit(v.Help, 255),
                ErrorTitle = Limit(v.Title, 32),
                Error = Limit(v.Help, 255),
            };
            var f = v.Field;
            switch (f.Kind)
            {
                case ImportFieldKind.Choice or ImportFieldKind.Boolean:
                    validation.Type = DataValidationValues.List;
                    validation.Append(new Formula1(v.ListSource ?? $"\"{string.Join(',', f.Kind == ImportFieldKind.Boolean ? ["SI", "NO"] : f.Choices)}\""));
                    break;
                case ImportFieldKind.Whole or ImportFieldKind.Number:
                    validation.Type = f.Kind == ImportFieldKind.Whole ? DataValidationValues.Whole : DataValidationValues.Decimal;
                    validation.Operator = DataValidationOperatorValues.Between;
                    validation.Append(
                        new Formula1(Number(f.Minimum ?? (f.Kind == ImportFieldKind.Whole ? int.MinValue : -999_999_999_999_999m))),
                        new Formula2(Number(f.Maximum ?? (f.Kind == ImportFieldKind.Whole ? int.MaxValue : 999_999_999_999_999m))));
                    break;
                case ImportFieldKind.Date:
                    validation.Type = DataValidationValues.Date;
                    validation.Operator = DataValidationOperatorValues.GreaterThan;
                    validation.Append(new Formula1("1"));
                    break;
                default:
                    validation.Type = DataValidationValues.TextLength;
                    validation.Operator = DataValidationOperatorValues.LessThanOrEqual;
                    validation.Append(new Formula1(f.MaxLength.ToString(CultureInfo.InvariantCulture)));
                    break;
            }

            return validation;
        }

        private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Limit(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

        private Cell? ToCell(XlsxValue value, int column, uint? rowStyle)
        {
            var reference = ColumnName(column) + _row.ToString(CultureInfo.InvariantCulture);
            var bold = value.Bold ? BoldStyle : rowStyle;
            switch (value.Value)
            {
                case null:
                    return null;
                case string text:
                    return new Cell
                    {
                        CellReference = reference,
                        DataType = CellValues.InlineString,
                        StyleIndex = bold,
                        InlineString = new InlineString(new Text(Clean(text)) { Space = SpaceProcessingModeValues.Preserve }),
                    };
                case decimal number:
                    return Numeric(reference, number.ToString(CultureInfo.InvariantCulture), bold ?? DecimalStyle);
                case int or long or short:
                    return Numeric(reference, Convert.ToString(value.Value, CultureInfo.InvariantCulture)!, bold);
                case double d:
                    return Numeric(reference, d.ToString("R", CultureInfo.InvariantCulture), bold);
                case bool flag:
                    return new Cell { CellReference = reference, DataType = CellValues.Boolean, StyleIndex = bold, CellValue = new CellValue(flag ? "1" : "0") };
                case DateOnly date:
                    return Numeric(reference, date.ToDateTime(TimeOnly.MinValue).ToOADate().ToString(CultureInfo.InvariantCulture), DateStyle);
                case DateTimeOffset instant:
                    return new Cell
                    {
                        CellReference = reference,
                        DataType = CellValues.InlineString,
                        StyleIndex = bold,
                        InlineString = new InlineString(new Text(instant.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture))),
                    };
                default:
                    return new Cell
                    {
                        CellReference = reference,
                        DataType = CellValues.InlineString,
                        StyleIndex = bold,
                        InlineString = new InlineString(new Text(Clean(Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? string.Empty))),
                    };
            }
        }

        private static Cell Numeric(string reference, string number, uint? style) =>
            new() { CellReference = reference, StyleIndex = style, CellValue = new CellValue(number) };

        /// <summary>Sin caracteres de control, que XML no admite; y nunca una fórmula (inyección en la hoja de cálculo).</summary>
        private static string Clean(string text)
        {
            var clean = text.Any(c => char.IsControl(c) && c is not '\t' and not '\n' and not '\r')
                ? new string([.. text.Where(c => !char.IsControl(c) || c is '\t' or '\n' or '\r')])
                : text;
            return clean.Length > 32_767 ? clean[..32_767] : clean;
        }
    }
}

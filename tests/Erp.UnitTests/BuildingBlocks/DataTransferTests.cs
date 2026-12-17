using System.Text;
using Erp.BuildingBlocks.DataTransfer;

namespace Erp.UnitTests.BuildingBlocks;

/// <summary>Lectura de valores y de archivos de importación, plantillas y escritura en streaming (ADR-0021).</summary>
public sealed class DataTransferTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("erp-transfer-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("1234.5", '.', 1234.5)]
    [InlineData("1234,5", ',', 1234.5)]
    [InlineData("-0,25", ',', -0.25)]
    [InlineData(" 7 ", '.', 7)]
    public void A_decimal_written_with_the_chosen_separator_is_read_exactly(string text, char separator, double expected)
    {
        var parsed = ImportValueParser.Parse(ImportField.Number("price", 4), new TableCell(text), separator);
        parsed.IsSuccess.ShouldBeTrue(parsed.IsFailure ? parsed.Error.Code : null);
        parsed.Value.ShouldBe((decimal)expected);
    }

    [Theory]
    [InlineData("1.234,5", ',', "imports.value.decimal_invalid")] // sin separador de miles: sería ambiguo
    [InlineData("1,5", '.', "imports.value.decimal_invalid")]
    [InlineData("1.23456", '.', "imports.value.too_many_decimals")]
    [InlineData("abc", '.', "imports.value.decimal_invalid")]
    [InlineData("-1", '.', "imports.value.out_of_range")]
    public void A_decimal_that_could_be_misread_is_rejected_with_a_stable_code(string text, char separator, string code)
    {
        var field = ImportField.Number("price", 4, minimum: 0);
        ImportValueParser.Parse(field, new TableCell(text), separator).Error.Code.ShouldBe(code);
    }

    [Fact]
    public void A_number_cell_from_xlsx_ignores_the_separator_and_rounds_away_binary_noise()
    {
        var parsed = ImportValueParser.Parse(ImportField.Number("price", 2), new TableCell("0.30000000000000004", CellKind.Number), ',');
        parsed.Value.ShouldBe(0.3m);
    }

    [Theory]
    [InlineData("2027-01-31")]
    [InlineData("31/01/2027")]
    [InlineData("46418")] // número de serie de Excel en una celda sin formato de fecha
    public void Dates_are_read_in_iso_day_first_or_excel_serial_form(string text)
    {
        var kind = text.Contains('/') || text.Contains('-') ? CellKind.Text : CellKind.Number;
        ImportValueParser.Parse(ImportField.Date("valid_from"), new TableCell(text, kind), '.').Value.ShouldBe(new DateOnly(2027, 1, 31));
    }

    [Theory]
    [InlineData("sí", true)]
    [InlineData("SI", true)]
    [InlineData("x", true)]
    [InlineData("No", false)]
    [InlineData("0", false)]
    public void Booleans_accept_the_usual_spellings(string text, bool expected) =>
        ImportValueParser.Parse(ImportField.Boolean("is_active"), new TableCell(text), '.').Value.ShouldBe(expected);

    [Fact]
    public void Required_text_choice_and_length_errors_carry_their_own_code()
    {
        ImportValueParser.Parse(ImportField.Text("sku", 5, required: true), TableCell.Empty, '.').Error.Code.ShouldBe("imports.value.required");
        ImportValueParser.Parse(ImportField.Text("sku", 5), new TableCell("123456"), '.').Error.Code.ShouldBe("imports.value.too_long");
        var choice = ImportField.Choice("type", ["stockable", "service"]);
        ImportValueParser.Parse(choice, new TableCell("Service"), '.').Value.ShouldBe("service");
        ImportValueParser.Parse(choice, new TableCell("kit"), '.').Error.Code.ShouldBe("imports.value.choice_invalid");
        ImportValueParser.Parse(ImportField.Text("sku", 5), new TableCell("   "), '.').Value.ShouldBeNull();
    }

    [Fact]
    public void A_csv_with_semicolons_quotes_line_breaks_and_blank_lines_keeps_the_spreadsheet_row_numbers()
    {
        var path = Write("datos.csv", "sku;name;notes\r\nA;\"Uno; con punto y coma\";\"dos\nlíneas\"\r\n\r\nB;\"Comillas \"\"dobles\"\"\";\n", Encoding.UTF8);
        using var reader = TableReader.Open(path, TableFormat.Csv);
        reader.Header.ShouldBe(["sku", "name", "notes"]);
        reader.Read().ShouldBeTrue();
        (reader.RowNumber, reader.CellAt(1).Text, reader.CellAt(2).Text).ShouldBe((2, "Uno; con punto y coma", "dos\nlíneas"));
        reader.Read().ShouldBeTrue();
        (reader.RowNumber, reader.CellAt(1).Text).ShouldBe((4, "Comillas \"dobles\""), "Como en la hoja de cálculo: la celda de dos líneas es una sola fila y la 3 está vacía.");
        reader.Read().ShouldBeFalse();
    }

    [Fact]
    public void A_csv_saved_by_an_old_spreadsheet_in_latin1_is_read_with_its_accents()
    {
        var path = Write("viejo.csv", "código,descripción\nA1,Café\n", Encoding.Latin1);
        using var reader = TableReader.Open(path, TableFormat.Csv);
        reader.Header.ShouldBe(["código", "descripción"]);
        reader.Read().ShouldBeTrue();
        reader.CellAt(1).Text.ShouldBe("Café");
    }

    [Fact]
    public void Fifty_thousand_xlsx_rows_are_written_and_read_back_streaming_with_constant_memory()
    {
        const int Rows = 50_000;
        var path = Path.Combine(_folder, "grande.xlsx");
        using (var file = File.Create(path))
        using (var writer = new XlsxStreamWriter(file))
        {
            var sheet = writer.AddSheet("Datos", [12, 30, 12, 12]);
            sheet.WriteRow([XlsxValue.Header("sku"), XlsxValue.Header("name"), XlsxValue.Header("price"), XlsxValue.Header("since")]);
            for (var i = 1; i <= Rows; i++)
            {
                sheet.WriteRow([$"P-{i:D6}", $"Producto número {i} con un nombre largo", new XlsxValue(i * 1.25m), new XlsxValue(new DateOnly(2027, 1, 1))]);
            }
        }

        var baseline = GC.GetTotalMemory(forceFullCollection: true);
        var peak = 0L;
        var count = 0;
        using (var reader = TableReader.Open(path, TableFormat.Xlsx))
        {
            reader.Header.ShouldBe(["sku", "name", "price", "since"]);
            while (reader.Read())
            {
                count++;
                if (count % 5_000 == 0)
                {
                    peak = Math.Max(peak, GC.GetTotalMemory(forceFullCollection: true) - baseline);
                    reader.RowNumber.ShouldBe(count + 1);
                    reader.CellAt(0).Text.ShouldBe($"P-{count:D6}");
                    ImportValueParser.Parse(ImportField.Number("price", 2), reader.CellAt(2), ',').Value.ShouldBe(count * 1.25m);
                    ImportValueParser.Parse(ImportField.Date("since"), reader.CellAt(3), '.').Value.ShouldBe(new DateOnly(2027, 1, 1));
                }
            }
        }

        count.ShouldBe(Rows);
        peak.ShouldBeLessThan(16L * 1024 * 1024, "Lee fila por fila: la memoria viva no crece con el archivo.");
    }

    [Fact]
    public void The_template_has_one_column_per_field_validations_instructions_and_a_hidden_sheet_for_long_lists()
    {
        var choices = Enumerable.Range(1, 60).Select(i => $"opcion_larga_{i:D2}").ToArray();
        var definition = new ImportDefinition(
            "sample.things",
            "sample.things.write",
            [ImportField.Text("code", 10, required: true), ImportField.Choice("kind", choices), ImportField.Number("amount", 2)]);
        var path = Path.Combine(_folder, "plantilla.xlsx");
        using (var file = File.Create(path))
        {
            ImportTemplate.Write(file, definition, key => key.Replace("imports.template.", string.Empty, StringComparison.Ordinal));
        }

        using var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(path, false);
        var sheets = document.WorkbookPart!.Workbook!.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().ToList();
        sheets.Select(s => s.Name!.Value).ShouldBe(
            ["data_sheet", "instructions_sheet", "lists_sheet"]);
        sheets[2].State!.Value.ShouldBe(DocumentFormat.OpenXml.Spreadsheet.SheetStateValues.Hidden);
        var data = (DocumentFormat.OpenXml.Packaging.WorksheetPart)document.WorkbookPart.GetPartById(sheets[0].Id!.Value!);
        data.Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.DataValidation>().Count().ShouldBe(3);

        using var reader = TableReader.Open(path, TableFormat.Xlsx);
        reader.Header.ShouldBe(["code", "kind", "amount"]);
        reader.Read().ShouldBeFalse("La plantilla llega vacía: solo títulos.");
    }

    [Fact]
    public void A_text_that_spreadsheets_would_run_as_a_formula_is_exported_inert()
    {
        using var text = new StringWriter();
        new CsvTableWriter(text, ',').WriteRow(["=HYPERLINK(\"x\")", "+1", "normal", 1.5m]);
        text.ToString().ShouldBe("\"'=HYPERLINK(\"\"x\"\")\";'+1;normal;1,5\r\n");
    }

    private string Write(string name, string content, Encoding encoding)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content, encoding);
        return path;
    }
}

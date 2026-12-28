using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.DataTransfer;

/// <summary>
/// Importación y exportación (ADR-0021) con Erp.Api, el trabajo del worker y PostgreSQL reales: simulación que no escribe,
/// errores exactos por fila y columna, carga por lotes reanudable, saldos iniciales y exportación asíncrona.
/// </summary>
public sealed class DataTransferApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Imports = DataTransferEndpoints.ImportsRoute;
    private const string Exports = DataTransferEndpoints.ExportsRoute;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await InventoryScenario.CreateAsync(fixture, _admin.TenantId);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Fifty_thousand_products_are_simulated_without_writing_and_then_loaded_skipping_exactly_the_rows_reported()
    {
        const int Rows = 50_000;
        var file = WriteXlsx(
            ["sku", "name", "type", "base_unit", "tracks_lots", "is_active"],
            Enumerable.Range(1, Rows).Select(i =>
            {
                var row = i + 1; // la 1 es la de títulos
                return new object?[]
                {
                    row == Rows + 1 ? "P-000002" : $"P-{row:D6}",
                    row == 101 ? null : $"Producto {i}",
                    "stockable",
                    row == 40_001 ? "zzz" : "unit",
                    row == 25_001 ? "talvez" : (i % 2 == 0 ? "no" : "sí"),
                    true,
                };
            }));

        var uploaded = await UploadAsync("catalog.products", "productos.xlsx", file);
        (uploaded.IsTemplate, uploaded.Job.Status, uploaded.Preview.Count).ShouldBe((true, ImportStatus.Uploaded, 5));

        var validated = await ValidateAsync(uploaded.Job.Id, new { });
        (validated.Status, validated.TotalRows, validated.ProcessedRows, validated.ErrorRows).ShouldBe((ImportStatus.Validated, Rows, Rows, 4));
        (await CountProductsAsync()).ShouldBe(0, "La simulación no escribe nada.");

        var errors = await ErrorsAsync(validated.Id);
        errors.Select(e => (e.Row, e.Field, e.Code)).ShouldBe(
        [
            (101, "name", "imports.value.required"),
            (25_001, "tracks_lots", "imports.value.boolean_invalid"),
            (40_001, "base_unit", "catalog.uom.unknown"),
            (Rows + 1, "sku", "imports.row.duplicated"),
        ]);
        errors[2].Value.ShouldBe("zzz");
        errors[2].Phase.ShouldBe("validate");

        // El reporte descargable trae lo mismo, con el título de la columna del archivo.
        var report = await DownloadAsync($"{Imports}/{validated.Id}/errors/file?format=csv");
        var lines = Encoding.UTF8.GetString(report).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Length.ShouldBe(5);
        lines[3].ShouldStartWith("40001;base_unit;");

        (await CodeAsync("POST", $"{Imports}/{validated.Id}/confirmation", HttpStatusCode.BadRequest, new { skipInvalid = false }))
            .ShouldBe("imports.job.has_errors");
        var confirmed = await OkAsync<ImportJobResponse>("POST", $"{Imports}/{validated.Id}/confirmation", new { skipInvalid = true });
        confirmed.Status.ShouldBe(ImportStatus.ImportQueued);

        var imported = await RunUntilDoneAsync(validated.Id);
        (imported.Status, imported.AppliedRows, imported.SkippedRows).ShouldBe((ImportStatus.CompletedWithErrors, Rows - 4, 4));
        (await CountProductsAsync()).ShouldBe(Rows - 4);
        (await ErrorsAsync(validated.Id)).Count(e => e.Phase == "import").ShouldBe(0, "Lo que la simulación aceptó, la carga lo guardó.");
    }

    [Fact]
    public async Task An_import_interrupted_mid_load_resumes_from_its_last_saved_batch_without_duplicating_rows()
    {
        const int Rows = 6_000;
        var file = Csv("sku,name,base_unit", Enumerable.Range(1, Rows).Select(i => $"R-{i:D5},Reanudable {i},unit"));
        var job = (await UploadAsync("catalog.products", "reanudable.csv", file)).Job;
        await ValidateAsync(job.Id, new { });
        await OkAsync<ImportJobResponse>("POST", $"{Imports}/{job.Id}/confirmation", new { skipInvalid = false });

        // El worker se cae a mitad de la carga: cancelado en cuanto guardó algún lote.
        using (var crash = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            var running = RunOnceAsync(crash.Token);
            while (!running.IsCompleted && (await GetJobAsync(job.Id)).AppliedRows == 0)
            {
                await Task.Delay(20, Ct);
            }

            await crash.CancelAsync();
            await Should.ThrowAsync<OperationCanceledException>(running);
        }

        var interrupted = await GetJobAsync(job.Id);
        interrupted.Status.ShouldBe(ImportStatus.Importing);
        interrupted.AppliedRows.ShouldBeInRange(1, Rows - 1);
        (await CountProductsAsync()).ShouldBe(interrupted.AppliedRows, "Cada lote guarda sus filas y su avance juntos.");

        // Otro worker lo retoma cuando vence el arriendo.
        await _stock.QueryAsync<Guid>("UPDATE infra.import_job SET lease_until = now() - interval '1 second' WHERE id = @Id RETURNING id", new { job.Id });
        var resumed = await RunUntilDoneAsync(job.Id);
        (resumed.Status, resumed.AppliedRows, resumed.ErrorRows).ShouldBe((ImportStatus.Completed, Rows, 0));
        (await CountProductsAsync()).ShouldBe(Rows);
    }

    [Fact]
    public async Task Opening_balances_post_opening_movements_at_the_cutoff_date_with_lot_and_cost_and_lock_after_the_first_real_document()
    {
        var plain = await _stock.CreateProductAsync("SALDO-1");
        var lots = await _stock.CreateProductAsync("SALDO-LOTE", lots: true, expiry: true);
        var warehouse = await WarehouseCodeAsync(_stock.Structure.WarehouseA);
        var cutoff = _stock.Today.AddDays(-10);
        var expiry = _stock.Today.AddYears(1);
        var file = Csv(
            "warehouse_code,sku,quantity,unit,unit_cost,lot_number,expires_on",
            [
                $"{warehouse},SALDO-1,10,,2500.5,,",
                $"{warehouse},SALDO-LOTE,2,box,10000,L-77,{expiry:yyyy-MM-dd}",
                $"{warehouse},SALDO-LOTE,3,unit,10000,,",
            ]);

        var job = (await UploadAsync("inventory.opening_balances", "saldos.csv", file)).Job;
        var validated = await ValidateAsync(job.Id, new { options = new Dictionary<string, string> { ["cutoff_date"] = $"{cutoff:yyyy-MM-dd}" } });
        validated.ErrorRows.ShouldBe(1);
        (await ErrorsAsync(job.Id)).Single().ShouldSatisfyAllConditions(
            e => e.Row.ShouldBe(4), e => e.Field.ShouldBe("lot_number"), e => e.Code.ShouldBe("inventory.lot.required"));
        (await _stock.BalanceAsync(plain)).OnHand.ShouldBe(0m, "La simulación no mueve existencias.");
        (await CodeAsync("POST", $"{Imports}/{job.Id}/confirmation", HttpStatusCode.BadRequest, new { skipInvalid = true }))
            .ShouldBe("imports.job.has_errors", "Los saldos iniciales van completos o no van.");

        var fixedFile = Csv(
            "warehouse_code,sku,quantity,unit,unit_cost,lot_number,expires_on",
            [$"{warehouse},SALDO-1,10,,2500.5,,", $"{warehouse},SALDO-LOTE,2,box,10000,L-77,{expiry:yyyy-MM-dd}"]);
        var fixedJob = (await UploadAsync("inventory.opening_balances", "saldos.csv", fixedFile)).Job;
        (await ValidateAsync(fixedJob.Id, new { options = new Dictionary<string, string> { ["cutoff_date"] = $"{cutoff:yyyy-MM-dd}" } }))
            .ErrorRows.ShouldBe(0);
        await OkAsync<ImportJobResponse>("POST", $"{Imports}/{fixedJob.Id}/confirmation", new { skipInvalid = false });
        (await RunUntilDoneAsync(fixedJob.Id)).Status.ShouldBe(ImportStatus.Completed);

        var movements = await _stock.QueryAsync<(string Kind, string Date, decimal QtyBase, decimal UnitCost, string? Lot)>(
            """
            SELECT m.kind, m.posting_date::text, m.qty_base, m.unit_cost, l.number
              FROM inventory.stock_movement m LEFT JOIN inventory.lot l ON l.tenant_id = m.tenant_id AND l.id = m.lot_id
             WHERE m.source_type = 'inventory.opening_balance' ORDER BY m.qty_base
            """);
        movements.ShouldBe(
        [
            ("opening_balance", $"{cutoff:yyyy-MM-dd}", 10m, 2500.5m, null),
            ("opening_balance", $"{cutoff:yyyy-MM-dd}", 24m, 10000m, "L-77"), // 2 cajas de 12; el costo es por unidad base
        ]);
        (await _stock.BalanceAsync(lots)).OnHand.ShouldBe(24m);
        (await _stock.CostAsync(lots)).ShouldBe((24m, 240000m, 10000m));
        (await _stock.CostAsync(plain)).ShouldBe((10m, 25005m, 2500.5m));

        // El primer documento real bloquea los saldos iniciales de la empresa.
        (await _stock.MoveAsync(StockRequest.Issue(MovementKind.Sale, NewSource("sales.invoice"), [Line(plain, _stock.A, 1)])))
            .IsSuccess.ShouldBeTrue();
        var late = (await UploadAsync("inventory.opening_balances", "tarde.csv", Csv("warehouse_code,sku,quantity,unit_cost", [$"{warehouse},SALDO-1,1,1"]))).Job;
        await ValidateAsync(late.Id, new { options = new Dictionary<string, string> { ["cutoff_date"] = $"{cutoff:yyyy-MM-dd}" } });
        (await ErrorsAsync(late.Id)).Single().Code.ShouldBe("inventory.opening_balance.locked");
    }

    [Fact]
    public async Task A_file_with_other_column_titles_is_loaded_with_a_mapping_the_user_saves_and_reuses()
    {
        var file = Csv("Código;Descripción;Unidad", ["V-1;Viejo uno;unit", "V-2;Viejo dos;unit"]);
        var uploaded = await UploadAsync("catalog.products", "erp-viejo.csv", file);
        uploaded.IsTemplate.ShouldBeFalse();
        uploaded.Job.Headers.ShouldBe(["Código", "Descripción", "Unidad"]);

        var mapping = new Dictionary<string, string> { ["sku"] = "Código", ["name"] = "Descripción", ["base_unit"] = "Unidad" };
        var validated = await ValidateAsync(uploaded.Job.Id, new { mapping, saveMappingAs = "ERP anterior" });
        validated.ErrorRows.ShouldBe(0);
        await OkAsync<ImportJobResponse>("POST", $"{Imports}/{validated.Id}/confirmation", new { skipInvalid = false });
        (await RunUntilDoneAsync(validated.Id)).AppliedRows.ShouldBe(2);

        var saved = await GetAsync<List<ImportMappingResponse>>($"{Imports}/definitions/catalog.products/mappings");
        saved.Single().ShouldSatisfyAllConditions(m => m.Name.ShouldBe("ERP anterior"), m => m.Mapping.ShouldBe(mapping));
        (await UploadAsync("catalog.products", "otra-vez.csv", file)).Mappings.Single().Name.ShouldBe("ERP anterior");

        // Sin mapeo, el archivo no trae las columnas obligatorias: error del trabajo (fila 0), sin revisar filas.
        var unmapped = (await UploadAsync("catalog.products", "sin-mapeo.csv", file)).Job;
        var rejected = await ValidateAsync(unmapped.Id, new { });
        (rejected.TotalRows, rejected.ErrorRows).ShouldBe((0, 1));
        (await ErrorsAsync(unmapped.Id)).Select(e => (e.Row, e.Code)).ShouldAllBe(e => e.Row == 0 && e.Code == "imports.mapping.column_missing");
    }

    [Fact]
    public async Task The_template_is_an_xlsx_built_from_the_definition_with_validations_and_an_instructions_sheet()
    {
        var bytes = await DownloadAsync($"{Imports}/definitions/inventory.opening_balances/template");
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, bytes, Ct);
            using var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(path, false);
            var sheets = document.WorkbookPart!.Workbook!.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Select(s => s.Name!.Value).ToList();
            sheets.ShouldBe(["Datos", "Instrucciones"]);
            var data = (DocumentFormat.OpenXml.Packaging.WorksheetPart)document.WorkbookPart.GetPartById(
                document.WorkbookPart.Workbook.Sheets.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().First().Id!.Value!);
            data.Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.DataValidation>().Count().ShouldBeGreaterThanOrEqualTo(5);

            using var reader = TableReader.Open(path, TableFormat.Xlsx);
            reader.Header.ShouldBe(OpeningBalanceFields);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_large_list_is_exported_asynchronously_to_xlsx_and_csv_with_the_same_filters_as_the_screen()
    {
        foreach (var sku in new[] { "EXP-1", "EXP-2", "OTRO-3" })
        {
            await _stock.CreateProductAsync(sku);
        }

        foreach (var format in new[] { "xlsx", "csv" })
        {
            var created = await AcceptedAsync<ExportJobResponse>(
                "POST", Exports, new { list = "catalog.products", format, parameters = new Dictionary<string, string> { ["search"] = "EXP" } });
            created.Status.ShouldBe(ExportStatus.Queued);
            while (await RunOnceAsync(Ct))
            {
                // Corre el worker hasta que no quede trabajo pendiente.
            }

            var done = await GetAsync<ExportJobResponse>($"{Exports}/{created.Id}");
            (done.Status, done.ProcessedRows).ShouldBe((ExportStatus.Completed, 2));
            done.FileName.ShouldEndWith("." + format);

            var path = Path.GetTempFileName();
            try
            {
                await File.WriteAllBytesAsync(path, await DownloadAsync($"{Exports}/{created.Id}/file"), Ct);
                using var reader = TableReader.Open(path, format == "xlsx" ? TableFormat.Xlsx : TableFormat.Csv);
                reader.Header[0].ShouldBe("SKU");
                var skus = new List<string?>();
                while (reader.Read())
                {
                    skus.Add(reader.CellAt(0).Text);
                }

                skus.ShouldBe(["EXP-1", "EXP-2"], ignoreOrder: true);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task Without_the_permission_of_an_import_or_list_its_endpoints_are_denied()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        (await GetAsync<List<ImportDefinitionResponse>>($"{Imports}/definitions", member)).ShouldBeEmpty();
        (await GetAsync<List<ExportListResponse>>($"{Exports}/lists", member)).ShouldBeEmpty();
        foreach (var (method, route, body) in new (string, string, object?)[]
        {
            ("GET", $"{Imports}/definitions/catalog.products/template", null),
            ("GET", $"{Imports}/definitions/catalog.products/mappings", null),
            ("PUT", $"{Imports}/mappings", new { definition = "catalog.products", name = "x", mapping = new Dictionary<string, string>() }),
            ("POST", Exports, new { list = "catalog.products", format = "csv" }),
        })
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(member, method, route, body), HttpStatusCode.Forbidden, "auth.permission_denied");
        }

        using var upload = await PostFileAsync(member, "catalog.products", "x.csv", Csv("sku,name,base_unit", ["A,B,unit"]));
        await AccessTestData.ShouldFailAsync(upload, HttpStatusCode.Forbidden, "auth.permission_denied");
    }

    [Fact]
    public async Task Jobs_and_their_files_are_only_visible_to_who_created_them_and_never_from_another_tenant()
    {
        var job = (await UploadAsync("catalog.products", "propio.csv", Csv("sku,name,base_unit", ["A,B,unit"]))).Job;
        var export = await AcceptedAsync<ExportJobResponse>("POST", Exports, new { list = "catalog.products", format = "csv" });

        using var colleague = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, administrator: true));
        using var stranger = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));
        foreach (var client in new[] { colleague, stranger })
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(client, "GET", $"{Imports}/{job.Id}"), HttpStatusCode.NotFound, "imports.job.not_found");
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(client, "GET", $"{Imports}/{job.Id}/errors"), HttpStatusCode.NotFound, "imports.job.not_found");
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(client, "POST", $"{Imports}/{job.Id}/validation", new { }), HttpStatusCode.NotFound, "imports.job.not_found");
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(client, "GET", $"{Exports}/{export.Id}/file"), HttpStatusCode.NotFound, "exports.job.not_found");
            (await GetAsync<CursorPage<ImportJobResponse>>(Imports, client)).Items.ShouldNotContain(j => j.Id == job.Id);
        }
    }

    private static readonly string[] OpeningBalanceFields =
        ["branch_code", "warehouse_code", "location_code", "sku", "quantity", "unit", "unit_cost", "lot_number", "expires_on", "serials"];

    private static byte[] Csv(string header, IEnumerable<string> rows) => Encoding.UTF8.GetBytes(string.Join("\n", [header, .. rows]) + "\n");

    private static byte[] WriteXlsx(string[] header, IEnumerable<object?[]> rows)
    {
        using var stream = new MemoryStream();
        using (var writer = new XlsxStreamWriter(stream))
        {
            var sheet = writer.AddSheet("Datos", [.. header.Select(_ => 16.0)]);
            sheet.WriteRow(header.Select(h => (XlsxValue)h));
            foreach (var row in rows)
            {
                sheet.WriteRow(row.Select(v => new XlsxValue(v)));
            }
        }

        return stream.ToArray();
    }

    private async Task<string> WarehouseCodeAsync(Guid id) =>
        await _stock.InScopeAsync(async (scope, ct) =>
            (await scope.GetRequiredService<IOrganizationDirectory>().FindWarehousesAsync([id], ct))[id].Code);

    private async Task<int> CountProductsAsync() =>
        (await _stock.QueryAsync<int>("SELECT count(*)::int FROM catalog.products")).Single();

    private async Task<bool> RunOnceAsync(CancellationToken cancellationToken) =>
        await PendingWork.IsPendingAsync<DataTransferJobs>(fixture.AppServices, _admin.TenantId, DataTransferStore.PendingSql) &&
        await fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId,
            (services, ct) => DataTransferJobs.RunNextAsync(services, new DataTransferOptions(), NullLogger.Instance, ct),
            cancellationToken);

    /// <summary>Lo que hace el worker: toma trabajos hasta que no quede ninguno. Anota cuánto tardó cada pasada.</summary>
    private async Task<ImportJobResponse> RunUntilDoneAsync(Guid jobId)
    {
        var watch = Stopwatch.StartNew();
        while (await RunOnceAsync(Ct))
        {
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromMinutes(20));
        }

        TestContext.Current.SendDiagnosticMessage($"Trabajo {jobId}: {watch.Elapsed}");
        // Una carga grande dura más que el token de prueba: el cliente lo renueva, como la SPA.
        _client.Dispose();
        _client = _api.ClientFor(_admin);
        return await GetJobAsync(jobId);
    }

    private Task<ImportJobResponse> GetJobAsync(Guid id) => GetAsync<ImportJobResponse>($"{Imports}/{id}");

    private async Task<UploadImportResponse> UploadAsync(string definition, string fileName, byte[] content)
    {
        using var response = await PostFileAsync(_client, definition, fileName, content);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<UploadImportResponse>(Ct))!;
    }

    private static async Task<HttpResponseMessage> PostFileAsync(HttpClient client, string definition, string fileName, byte[] content)
    {
        using var body = new ByteArrayContent(content);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return await client.PostAsync($"{Imports}/definitions/{definition}/files?fileName={Uri.EscapeDataString(fileName)}", body, Ct);
    }

    /// <summary>Encola la validación y la corre con el worker.</summary>
    private async Task<ImportJobResponse> ValidateAsync(Guid jobId, object body)
    {
        (await AcceptedAsync<ImportJobResponse>("POST", $"{Imports}/{jobId}/validation", body)).Status.ShouldBe(ImportStatus.ValidationQueued);
        return await RunUntilDoneAsync(jobId);
    }

    private async Task<List<ImportRowErrorResponse>> ErrorsAsync(Guid jobId)
    {
        var all = new List<ImportRowErrorResponse>();
        string? cursor = null;
        do
        {
            var page = await GetAsync<CursorPage<ImportRowErrorResponse>>(
                $"{Imports}/{jobId}/errors?limit=200{(cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor))}");
            all.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        return all;
    }

    private async Task<byte[]> DownloadAsync(string route)
    {
        using var response = await _client.GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }

    private async Task<T> GetAsync<T>(string route, HttpClient? client = null)
    {
        using var response = await (client ?? _client).GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<T> OkAsync<T>(string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<T> AcceptedAsync<T>(string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        using var problem = System.Text.Json.JsonDocument.Parse(text);
        return problem.RootElement.GetProperty("code").GetString()!;
    }
}

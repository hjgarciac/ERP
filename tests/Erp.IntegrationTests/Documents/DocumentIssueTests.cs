using Dapper;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Persistence;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.IntegrationTests.Support;
using Npgsql;
using static Erp.IntegrationTests.Documents.DocumentScenario;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Documents;

/// <summary>Emisión de documentos con PostgreSQL real: atómica, inmutable, con consecutivo sin huecos y existencias.</summary>
public sealed class DocumentIssueTests(PostgresFixture fixture) : IAsyncLifetime
{
    private DocumentScenario _docs = null!;

    public async ValueTask InitializeAsync() => _docs = await DocumentScenario.CreateAsync(fixture);

    public async ValueTask DisposeAsync() => await _docs.DisposeAsync();

    [Fact]
    public async Task Issuing_calculates_takes_the_number_moves_stock_fixes_the_rules_version_and_publishes_the_event()
    {
        var taxes = await _docs.PublishTaxAsync(10m);
        var product = await _docs.Stock.CreateProductAsync("EMITIR");
        await _docs.Stock.StockAsync(Line(product, _docs.Stock.A, 10));
        var id = await _docs.DraftAsync(_docs.StockLine(product, 3, 100m), ServiceLine(1, 50m));

        var issued = await _docs.IssueAsync(id);

        issued.IsSuccess.ShouldBeTrue(issued.IsFailure ? issued.Error.Code : null);
        var document = (await _docs.FindAsync(id))!;
        (document.Status, document.NumberText, document.IsEditable).ShouldBe((DocumentStates.Issued, Prefix + "1", false));
        (document.NetTotal, document.TaxTotal, document.Total).ShouldBe((350m, 35m, 385m));
        (document.TaxRuleSetId, document.TaxRuleSetVersion).ShouldBe((taxes, 1));
        (document.ExchangeRate, document.ExchangeRateSource).ShouldBe((1m, RateSources.SameCurrency));
        document.DocumentDate.ShouldBe(_docs.Stock.Today);
        document.Taxes.ShouldHaveSingleItem().Amount.ShouldBe(35m);
        (await _docs.Stock.BalanceAsync(product, _docs.Stock.A)).OnHand.ShouldBe(7m);
        (await _docs.NextNumberAsync()).ShouldBe(2);
        _docs.Published.Events.OfType<DocumentIssued>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                e => e.Number.ShouldBe(Prefix + "1"),
                e => e.Store.ShouldBe(TestDocumentsDbContext.SchemaName),
                e => e.Total.ShouldBe(385m));
    }

    [Fact]
    public async Task Issued_document_cannot_be_edited_through_the_domain_nor_directly_in_the_database()
    {
        await _docs.PublishTaxAsync(10m);
        var id = await _docs.DraftAsync(ServiceLine(2, 10m));
        (await _docs.IssueAsync(id)).IsSuccess.ShouldBeTrue();

        var edited = await _docs.WithEngineAsync(async (engine, ct) =>
        {
            var document = (await engine.FindAsync(id, ct))!;
            return document.AddLine(ServiceLine(1, 1m));
        });
        edited.Error.Code.ShouldBe(DocumentErrors.NotEditable.Code);
        (await _docs.IssueAsync(id)).Error.Code.ShouldBe(DocumentErrors.NotEditable.Code);
        var draft = await _docs.DraftAsync(ServiceLine(1, 5m));

        await using var connection = await fixture.OpenAppConnectionAsync(_docs.TenantId);
        foreach (var sql in new[]
                 {
                     "UPDATE doc_test.document SET total = 1 WHERE id = @id",
                     "UPDATE doc_test.document SET number = 99 WHERE id = @id",
                     "DELETE FROM doc_test.document WHERE id = @id",
                     "UPDATE doc_test.document_line SET quantity = 5 WHERE document_id = @id",
                     "DELETE FROM doc_test.document_line WHERE document_id = @id",
                     // Tampoco recibe líneas: ni nuevas ni las de un borrador.
                     """
                     INSERT INTO doc_test.document_line
                     SELECT (jsonb_populate_record(l, jsonb_build_object('id', gen_random_uuid(), 'line_number', 9))).* FROM doc_test.document_line AS l WHERE document_id = @id
                     """,
                     "UPDATE doc_test.document_line SET document_id = @id, line_number = 9 WHERE document_id = @draft",
                     "UPDATE doc_test.document_line SET document_id = @draft, line_number = 9 WHERE document_id = @id",
                     "DELETE FROM doc_test.document_tax WHERE document_id = @id",
                     "DELETE FROM doc_test.document_line_tax WHERE document_id = @id",
                 })
        {
            var error = await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(sql, new { id, draft }), sql);
            (error.SqlState, error.MessageText).ShouldBe((DocumentMigrations.ImmutableSqlState, DocumentMigrations.ImmutableMessage), sql);
        }

        // Las de un borrador sí se tocan.
        (await connection.ExecuteAsync("UPDATE doc_test.document_line SET description = 'otra' WHERE document_id = @draft", new { draft })).ShouldBe(1);

        // Lo que sí cambia después de emitir: el PDF (y los estados, por transición).
        (await connection.ExecuteAsync("UPDATE doc_test.document SET pdf_object_key = 'x.pdf' WHERE id = @id", new { id })).ShouldBe(1);
        (await _docs.FindAsync(id))!.Total.ShouldBe(22m);
    }

    [Fact]
    public async Task A_failure_in_the_middle_of_issuing_rolls_back_stock_and_number_and_leaves_the_draft()
    {
        var product = await _docs.Stock.CreateProductAsync("REVERTIR");
        await _docs.Stock.StockAsync(Line(product, _docs.Stock.A, 10));
        var failing = await _docs.DraftAsync(_docs.StockLine(product, 4, 100m));
        _docs.Failures.Documents.Add(failing);

        // El efecto de prueba falla después de descontar las existencias.
        (await _docs.IssueAsync(failing)).Error.Code.ShouldBe(FailureSwitch.Failure.Code);

        await ExpectUntouchedAsync(failing, product, onHand: 10m, nextNumber: 1);

        // Falla después de tomar el consecutivo: al publicar el evento.
        _docs.Failures.Documents.Remove(failing);
        _docs.Published.FailOn[failing] = true;
        await Should.ThrowAsync<InvalidOperationException>(() => _docs.IssueAsync(failing));

        await ExpectUntouchedAsync(failing, product, onHand: 10m, nextNumber: 1);

        // Sin la falla se emite con el número que no se consumió: no quedan huecos.
        _docs.Published.FailOn.Clear();
        (await _docs.IssueAsync(failing)).Value.NumberText.ShouldBe(Prefix + "1");
        (await _docs.Stock.BalanceAsync(product, _docs.Stock.A)).OnHand.ShouldBe(6m);
    }

    [Fact]
    public async Task Without_stock_the_issue_fails_before_taking_a_number()
    {
        var product = await _docs.Stock.CreateProductAsync("SINSTOCK");
        await _docs.Stock.StockAsync(Line(product, _docs.Stock.A, 1));
        var id = await _docs.DraftAsync(_docs.StockLine(product, 2, 100m));

        (await _docs.IssueAsync(id)).IsFailure.ShouldBeTrue();

        await ExpectUntouchedAsync(id, product, onHand: 1m, nextNumber: 1);
    }

    [Fact]
    public async Task Recalculating_an_issued_document_uses_its_rules_version_even_after_a_new_one_is_published()
    {
        var first = await _docs.PublishTaxAsync(10m);
        var id = await _docs.DraftAsync(ServiceLine(3, 33.33m), ServiceLine(1, 0.07m));
        (await _docs.IssueAsync(id)).IsSuccess.ShouldBeTrue();
        var second = await _docs.PublishTaxAsync(20m);

        var recalculated = await _docs.WithEngineAsync(async (engine, ct) =>
            await engine.CalculateAsync((await engine.FindAsync(id, ct))!, ct));
        var issued = (await _docs.FindAsync(id))!;

        recalculated.Value.TaxRuleSetId.ShouldBe(first);
        (recalculated.Value.TaxTotal, recalculated.Value.Total, recalculated.Value.RoundingAdjustment)
            .ShouldBe((issued.TaxTotal, issued.Total, issued.RoundingAdjustment));
        recalculated.Value.Lines.Select(l => l.Net).ShouldBe(issued.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.NetAmount));

        // Un documento nuevo sí usa la versión vigente.
        var later = await _docs.DraftAsync(ServiceLine(1, 100m));
        (await _docs.IssueAsync(later)).Value.ShouldSatisfyAllConditions(
            d => d.TaxRuleSetId.ShouldBe(second),
            d => d.TaxTotal.ShouldBe(20m));
    }

    [Fact]
    public async Task Links_tell_what_is_pending_and_no_document_can_take_more_than_that()
    {
        var order = await _docs.DraftAsync(ServiceLine(10, 5m));
        (await _docs.IssueAsync(order)).IsSuccess.ShouldBeTrue();
        var orderLine = (await _docs.FindAsync(order))!.Lines.Single().Id;

        var first = await LinkedDraftAsync(order, orderLine, 6);
        (await _docs.IssueAsync(first)).IsSuccess.ShouldBeTrue();
        var draftOnly = await LinkedDraftAsync(order, orderLine, 3);

        var pending = await _docs.WithEngineAsync((engine, ct) => engine.GetPendingAsync(order, DocumentLinkKinds.Invoice, ct));
        pending.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Ordered.ShouldBe(10m),
            p => p.Linked.ShouldBe(6m),
            p => p.Pending.ShouldBe(4m));

        var excess = await LinkedDraftAsync(order, orderLine, 5);
        (await _docs.IssueAsync(excess)).Error.Code.ShouldBe(DocumentErrors.LinkExceedsPending.Code);
        (await _docs.IssueAsync(draftOnly)).IsSuccess.ShouldBeTrue();
        (await _docs.WithEngineAsync((engine, ct) => engine.GetPendingAsync(order, DocumentLinkKinds.Invoice, ct)))
            .Single().Pending.ShouldBe(1m);
    }

    [Fact]
    public async Task Another_tenant_cannot_see_nor_issue_the_document()
    {
        var id = await _docs.DraftAsync(ServiceLine(1, 10m));
        var intruder = await fixture.CreateTenantAsync(plan: "sme");

        (await _docs.FindAsync(id, intruder)).ShouldBeNull();
        (await _docs.WithEngineAsync((engine, ct) => engine.IssueAsync(id, null, ct), intruder)).Error.Code
            .ShouldBe(DocumentErrors.NotFound.Code);
        await using var connection = await fixture.OpenAppConnectionAsync(intruder);
        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM doc_test.document WHERE id = @id", new { id })).ShouldBe(0);
        (await _docs.FindAsync(id))!.IsEditable.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true, "nuevo")]
    [InlineData(false, "de otro")]
    public async Task A_pdf_is_attached_even_if_the_document_changed_while_it_was_generated(bool replace, string expected)
    {
        var id = await _docs.DraftAsync(ServiceLine(1, 10m));
        (await _docs.IssueAsync(id)).IsSuccess.ShouldBeTrue();

        var attached = await _docs.WithEngineAsync(async (engine, ct) =>
        {
            // Como el generador: lee el documento, tarda en convertirlo y entretanto alguien más lo cambia.
            (await engine.FindAsync(id, ct)).ShouldNotBeNull();
            await _docs.WithEngineAsync((other, token) => ((IDocumentStore)other).AttachPdfAsync(id, "de otro", true, token));
            return await ((IDocumentStore)engine).AttachPdfAsync(id, "nuevo", replace, ct);
        });

        attached.IsSuccess.ShouldBeTrue();
        var document = (await _docs.FindAsync(id))!;
        (document.PdfObjectKey, document.Lines.Count).ShouldBe((expected, 1));
    }

    private Task<Guid> LinkedDraftAsync(Guid source, Guid sourceLine, decimal quantity) => _docs.WithEngineAsync(async (engine, ct) =>
    {
        var structure = _docs.Stock.Structure;
        var target = engine.CreateDraft(DocumentsTestModule.Invoice, new DocumentHeader(structure.Company, structure.BranchA, "USD", "USD")).Value;
        var line = target.AddLine(ServiceLine(quantity, 5m)).Value;
        var origin = (await engine.FindAsync(source, ct))!;
        engine.Link(target, line.Id, origin, sourceLine, DocumentLinkKinds.Invoice, quantity).IsSuccess.ShouldBeTrue();
        await engine.SaveAsync(ct);
        return target.Id;
    });

    private async Task ExpectUntouchedAsync(Guid id, Modules.Catalog.Domain.Products.Product product, decimal onHand, long nextNumber)
    {
        (await _docs.Stock.BalanceAsync(product, _docs.Stock.A)).OnHand.ShouldBe(onHand);
        (await _docs.NextNumberAsync()).ShouldBe(nextNumber);
        var document = (await _docs.FindAsync(id))!;
        (document.Status, document.Number, document.IsEditable).ShouldBe((DocumentStates.Draft, null, true));
        _docs.Published.Events.OfType<DocumentIssued>().ShouldNotContain(e => e.DocumentId == id);
    }
}

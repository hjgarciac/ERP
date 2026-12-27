using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Erp.UnitTests.Documents.DocumentFixtures;

namespace Erp.UnitTests.Documents;

public sealed class DocumentRenderingTests
{
    [Fact]
    public async Task Default_template_shows_number_translated_labels_and_amounts_with_the_currency_decimals()
    {
        var document = await IssuedDocumentAsync();
        using var provider = new ServiceCollection().AddErpDocuments().AddSingleton<ICompanyProfiles>(new UnpackagedCompanies()).BuildServiceProvider();
        using var scope = provider.CreateScope();

        var html = await scope.ServiceProvider.GetRequiredService<DocumentHtmlRenderer>()
            .RenderAsync(document, "es-CO", 2, CancellationToken.None);

        html.ShouldContain("T15");
        html.ShouldContain("Base gravable");
        html.ShouldContain("Artículo");
        html.ShouldContain("1.234,50");
    }

    [Fact]
    public async Task Quantities_and_rates_use_the_language_separators_without_trailing_zeros()
    {
        var type = Type();
        var document = Draft(type, Line(2.5m, 1000m));
        document.ApplyCalculation(await CalculateAsync(document, type, Taxes(12.5m))).IsSuccess.ShouldBeTrue();
        using var provider = new ServiceCollection().AddErpDocuments().AddSingleton<ICompanyProfiles>(new UnpackagedCompanies()).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var renderer = scope.ServiceProvider.GetRequiredService<DocumentHtmlRenderer>();

        var spanish = await renderer.RenderAsync(Issued(document), "es-CO", 2, CancellationToken.None);
        var english = await renderer.RenderAsync(document, "en-US", 2, CancellationToken.None);

        spanish.ShouldContain(">2,5<");
        spanish.ShouldContain("12,5 %");
        spanish.ShouldContain("2.812,50");
        english.ShouldContain(">2.5<");
        english.ShouldContain("12.5 %");
        english.ShouldContain("2,812.50");
    }

    [Fact]
    public async Task Pdf_is_generated_once_stored_under_the_tenant_and_attached_to_the_document()
    {
        var tenant = Guid.CreateVersion7();
        var document = await IssuedDocumentAsync();
        var store = new FakeStore(document);
        var storage = new FakeStorage();
        var services = new ServiceCollection().AddErpDocuments().AddSingleton<ICompanyProfiles>(new UnpackagedCompanies()).AddLogging();
        services.Configure<DocumentPdfOptions>(o => o.Enabled = true);
        services.AddSingleton(store);
        services.AddSingleton(new DocumentStoreRegistration("doc_test", typeof(FakeStore)));
        services.AddSingleton<IHtmlToPdfConverter, FakeConverter>();
        services.AddSingleton<IObjectStorage>(storage);
        services.AddSingleton<IDocumentCurrencies, FakeCurrencies>();
        services.AddSingleton<ITenantContext>(new FixedTenant(tenant));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var generator = scope.ServiceProvider.GetRequiredService<DocumentPdfGenerator>();

        var first = await generator.GenerateAsync(document.Id, "doc_test", null, CancellationToken.None);
        var second = await generator.GenerateAsync(document.Id, "doc_test", null, CancellationToken.None);

        first.Value.ShouldBe($"tenants/{tenant:N}/doc_test/test.invoice/2026/06/{document.Id:N}.pdf");
        second.Value.ShouldBe(first.Value);
        storage.Keys.ShouldBe([first.Value!]);
        document.PdfObjectKey.ShouldBe(first.Value);

        // La versión del documento validado reemplaza a la primera, y el mensaje de emisión repetido ya no la deshace.
        var validated = await generator.GenerateAsync(document.Id, "doc_test", DocumentPdfGenerator.FiscalVersion, CancellationToken.None);
        validated.Value.ShouldBe($"tenants/{tenant:N}/doc_test/test.invoice/2026/06/{document.Id:N}-fiscal.pdf");
        (await generator.GenerateAsync(document.Id, "doc_test", null, CancellationToken.None)).Value.ShouldBe(validated.Value);
        (await generator.GenerateAsync(document.Id, "doc_test", DocumentPdfGenerator.FiscalVersion, CancellationToken.None)).Value.ShouldBe(validated.Value);
        storage.Keys.ShouldBe([first.Value!, validated.Value!]);
        document.PdfObjectKey.ShouldBe(validated.Value);
    }

    [Theory]
    [InlineData("es-CO", "SIMULADO, SIN VALIDEZ FISCAL")]
    [InlineData("en-US", "SIMULATED, NO FISCAL VALIDITY")]
    public async Task A_simulated_document_is_marked_whatever_the_template_and_shows_its_code_and_qr(string language, string mark)
    {
        var fiscal = new FiscalPrint(true, "SIMULADO-abc", "contenido del código");

        var html = await RenderAsync(fiscal, language);
        html.ShouldContain(mark);
        html.ShouldContain("SIMULADO-abc");
        html.ShouldContain("src=\"data:image/png;base64,");

        var custom = await RenderAsync(fiscal, language, "<html><body class=\"x\"><p>Propia</p></body></html>");
        custom.ShouldStartWith("<html><body class=\"x\"><div");
        custom.ShouldContain(mark);
        (await RenderAsync(fiscal, language, "Sin etiquetas")).ShouldContain(mark);
    }

    [Fact]
    public async Task Only_a_simulated_document_is_marked_and_one_not_validated_yet_says_so()
    {
        var real = await RenderAsync(new FiscalPrint(false, "abc", "qr"), "es-CO");
        real.ShouldNotContain("SIMULADO");
        real.ShouldNotContain("sin validar");

        var waiting = await RenderAsync(new FiscalPrint(false, null, null), "es-CO");
        waiting.ShouldContain("sin validar todavía");
        waiting.ShouldNotContain("data:image/png");

        var plain = await RenderAsync(null, "es-CO");
        plain.ShouldNotContain("sin validar");
        plain.ShouldNotContain("SIMULADO");
    }

    private static async Task<string> RenderAsync(FiscalPrint? fiscal, string language, string? template = null)
    {
        var services = new ServiceCollection().AddErpDocuments().AddSingleton<ICompanyProfiles>(new UnpackagedCompanies());
        services.AddSingleton<IDocumentPrintDataSource>(new FiscalData(fiscal));
        if (template is not null)
        {
            services.AddScoped<IPrintTemplateProvider>(_ => new CustomTemplate(template));
        }

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DocumentHtmlRenderer>()
            .RenderAsync(await IssuedDocumentAsync(), language, 2, CancellationToken.None);
    }

    private sealed class CustomTemplate(string template) : IPrintTemplateProvider
    {
        public Task<string?> FindAsync(PrintTemplateRequest request, CancellationToken cancellationToken) => Task.FromResult<string?>(template);
    }

    private sealed class FiscalData(FiscalPrint? fiscal) : IDocumentPrintDataSource
    {
        public Task AddAsync(Document document, IDictionary<string, object?> model, CancellationToken cancellationToken)
        {
            fiscal?.AddTo(model);
            return Task.CompletedTask;
        }
    }

    private static async Task<Document> IssuedDocumentAsync()
    {
        var type = Type();
        var document = Draft(type, Line(1, 1234.5m));
        document.ApplyCalculation(await CalculateAsync(document, type, Taxes())).IsSuccess.ShouldBeTrue();
        return Issued(document);
    }

    private sealed class FakeStore(Document document) : IDocumentStore
    {
        public Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<Document?>(id == document.Id ? document : null);

        public Task<Document?> FindHeaderAsync(Guid id, CancellationToken cancellationToken) => FindAsync(id, cancellationToken);

        public Task<IReadOnlyList<Document>> ListIssuedAsync(
            Guid companyId, IReadOnlyCollection<string>? types, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result> AttachPdfAsync(Guid id, string objectKey, bool replace, CancellationToken cancellationToken)
        {
            document.AttachPdf(objectKey, DateTimeOffset.UnixEpoch);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> MoveFiscalAsync(Guid id, string transition, string? reason, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result> ReopenFiscalAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeConverter : IHtmlToPdfConverter
    {
        public Task<byte[]> ConvertAsync(string html, CancellationToken cancellationToken) => Task.FromResult("%PDF-fake"u8.ToArray());
    }

    private sealed class FakeStorage : IObjectStorage
    {
        public List<string> Keys { get; } = [];

        public Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
        {
            Keys.Add(key);
            return Task.CompletedTask;
        }

        public Task<Stream?> GetAsync(string key, CancellationToken cancellationToken) => Task.FromResult<Stream?>(null);
    }

    private sealed class FakeCurrencies : IDocumentCurrencies
    {
        public Task<DocumentCurrency?> FindAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<DocumentCurrency?>(new DocumentCurrency(TwoDecimals));

        public Task<Result<FixedRate>> GetRateAsync(
            string from, string to, DateOnly date, TimeOnly time, string rateType, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(FixedRate.Same(rateType)));
    }

    private sealed class FixedTenant(Guid id) : ITenantContext
    {
        public Guid? TenantId => id;
    }
}

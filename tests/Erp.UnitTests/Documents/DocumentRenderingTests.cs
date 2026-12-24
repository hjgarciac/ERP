using Erp.Localization.Abstractions.Companies;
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

        var first = await generator.GenerateAsync(document.Id, "doc_test", CancellationToken.None);
        var second = await generator.GenerateAsync(document.Id, "doc_test", CancellationToken.None);

        first.Value.ShouldBe($"tenants/{tenant:N}/doc_test/test.invoice/2026/06/{document.Id:N}.pdf");
        second.Value.ShouldBe(first.Value);
        storage.Keys.ShouldBe([first.Value!]);
        document.PdfObjectKey.ShouldBe(first.Value);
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

        public Task<Result> AttachPdfAsync(Guid id, string objectKey, CancellationToken cancellationToken)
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

using Amazon.Runtime;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Rendering;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Documents.DocumentScenario;

namespace Erp.IntegrationTests.Documents;

/// <summary>
/// El PDF de punta a punta, con las mismas imágenes del compose local: el handler del worker recibe
/// <see cref="DocumentIssued"/>, arma el HTML, Gotenberg lo convierte y el archivo queda en MinIO.
/// </summary>
public sealed class DocumentPdfEndToEndTests(PostgresFixture fixture) : IAsyncLifetime
{
    // Mismas imágenes que deploy/local/compose.yaml. MinIO ya no publica imágenes: la de Chainguard, fijada por digest.
    private const string GotenbergImage = "gotenberg/gotenberg:8.25.1";
    private const string MinioImage = "cgr.dev/chainguard/minio@sha256:2ef0154c31a4a98c80a338a39776e8797c13068bcfd9313fa77b8de95584fae5";
    private const string AccessKey = "erp_test";
    private const string SecretKey = "erp_test_secret";
    private const string Bucket = "erp-documents";

    private readonly IContainer _gotenberg = new ContainerBuilder(GotenbergImage)
        .WithPortBinding(3000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(3000).ForPath("/health")))
        .Build();

    private readonly IContainer _minio = new ContainerBuilder(MinioImage)
        .WithCommand("server", "/data")
        .WithEnvironment("MINIO_ROOT_USER", AccessKey)
        .WithEnvironment("MINIO_ROOT_PASSWORD", SecretKey)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/minio/health/live")))
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string StorageUrl => $"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}";

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_gotenberg.StartAsync(Ct), _minio.StartAsync(Ct));
        using var s3 = Client();
        await s3.PutBucketAsync(Bucket, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _gotenberg.DisposeAsync();
        await _minio.DisposeAsync();
    }

    [Fact]
    public async Task The_worker_turns_an_issued_document_into_a_pdf_stored_once_in_object_storage()
    {
        var configuration = ErpServices.Configuration(new Dictionary<string, string?>
        {
            ["Documents:Pdf:Enabled"] = "true",
            ["Documents:Pdf:GotenbergUrl"] = $"http://{_gotenberg.Hostname}:{_gotenberg.GetMappedPublicPort(3000)}",
            ["Documents:Storage:ServiceUrl"] = StorageUrl,
            ["Documents:Storage:AccessKey"] = AccessKey,
            ["Documents:Storage:SecretKey"] = SecretKey,
            ["Documents:Storage:Bucket"] = Bucket,
        });
        await using var docs = await DocumentScenario.CreateAsync(fixture, services => services.AddErpDocumentsWorker(configuration));
        await docs.PublishTaxAsync(10m);
        var id = await docs.DraftAsync(ServiceLine(3, 1234.5m), ServiceLine(1, 99.99m) with { DiscountPercent = 10m });
        (await docs.IssueAsync(id)).IsSuccess.ShouldBeTrue();
        var issued = docs.Published.Events.OfType<DocumentIssued>().Single();

        // Lo que hace Wolverine en el worker, dos veces: el mensaje puede llegar repetido.
        for (var delivery = 0; delivery < 2; delivery++)
        {
            await docs.InScopeAsync(async (scope, ct) =>
            {
                await DocumentPdfHandler.Handle(issued, scope.GetRequiredService<DocumentPdfGenerator>(), ct);
                return 0;
            });
        }

        var document = (await docs.FindAsync(id))!;
        document.PdfObjectKey.ShouldBe($"tenants/{docs.TenantId:N}/doc_test/{DocumentsTestModule.Invoice}/{document.DocumentDate:yyyy/MM}/{id:N}.pdf");
        document.PdfGeneratedAt.ShouldNotBeNull();

        using var s3 = Client();
        var objects = await s3.ListObjectsV2Async(new Amazon.S3.Model.ListObjectsV2Request { BucketName = Bucket }, Ct);
        objects.S3Objects.ShouldHaveSingleItem().Key.ShouldBe(document.PdfObjectKey);
        var pdf = await docs.InScopeAsync(async (scope, ct) =>
        {
            await using var stream = (await scope.GetRequiredService<IObjectStorage>().GetAsync(document.PdfObjectKey!, ct))!;
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, ct);
            return copy.ToArray();
        });
        pdf.Take(5).ShouldBe("%PDF-"u8.ToArray());
        pdf.Length.ShouldBeGreaterThan(1000);

        // Para mirarlo a ojo: ERP_TEST_PDF_OUTPUT=ruta del archivo.
        if (Environment.GetEnvironmentVariable("ERP_TEST_PDF_OUTPUT") is { Length: > 0 } output)
        {
            await File.WriteAllBytesAsync(output, pdf, Ct);
        }
    }

    private AmazonS3Client Client() =>
        new(new BasicAWSCredentials(AccessKey, SecretKey), new AmazonS3Config { ServiceURL = StorageUrl, ForcePathStyle = true });
}

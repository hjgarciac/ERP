using System.Globalization;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Translations;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Documents.Rendering;

/// <summary>Lo que los procesos del worker hacen con los documentos de un módulo, sin conocer su DbContext.</summary>
internal interface IDocumentStore
{
    Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<Result> AttachPdfAsync(Guid id, string objectKey, CancellationToken cancellationToken);

    /// <summary>Aplica una transición fiscal; si el documento ya está en su estado final, no hace nada.</summary>
    Task<Result> MoveFiscalAsync(Guid id, string transition, string? reason, CancellationToken cancellationToken);

    /// <summary>Vuelve al estado con que se emite, para transmitirlo otra vez.</summary>
    Task<Result> ReopenFiscalAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Un módulo que guarda documentos en su esquema.</summary>
internal sealed record DocumentStoreRegistration(string Store, Type EngineType);

internal sealed class DocumentStores(IEnumerable<DocumentStoreRegistration> registrations, IServiceProvider services)
{
    public IDocumentStore? Find(string store) =>
        registrations.FirstOrDefault(r => r.Store == store) is { } registration
            ? (IDocumentStore)services.GetRequiredService(registration.EngineType)
            : null;
}

/// <summary>
/// Genera el PDF de un documento emitido: plantilla → HTML → PDF (Gotenberg) → almacenamiento de objetos, y guarda dónde
/// quedó. Corre en Erp.Worker al recibir <see cref="DocumentIssued"/>, nunca en la transacción de emisión. Idempotente: si
/// el documento ya tiene PDF no hace nada (el mensaje puede llegar más de una vez).
/// </summary>
public sealed partial class DocumentPdfGenerator(
    IServiceProvider services,
    DocumentHtmlRenderer renderer,
    IDocumentCurrencies currencies,
    ITenantContext tenant,
    IOptions<DocumentPdfOptions> options,
    ILogger<DocumentPdfGenerator> logger)
{
    public async Task<Result<string?>> GenerateAsync(Guid documentId, string store, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return Result.Success<string?>(null);
        }

        var documents = services.GetRequiredService<DocumentStores>().Find(store);
        if (documents is null)
        {
            LogUnknownStore(logger, store, documentId);
            return Result.Success<string?>(null);
        }

        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document is null || document.IsEditable)
        {
            return Result.Failure<string?>(DocumentErrors.NotFound);
        }

        if (document.PdfObjectKey is { } existing)
        {
            return Result.Success<string?>(existing);
        }

        var decimals = (await currencies.FindAsync(document.CurrencyCode, cancellationToken))?.Currency.DecimalPlaces ?? 2;
        var html = await renderer.RenderAsync(document, TranslationCatalog.DefaultLanguage, decimals, cancellationToken);
        var pdf = await services.GetRequiredService<IHtmlToPdfConverter>().ConvertAsync(html, cancellationToken);
        var key = ObjectKey(tenant.TenantId ?? throw new InvalidOperationException("El PDF se genera en el alcance de un tenant."), store, document);
        using (var content = new MemoryStream(pdf, writable: false))
        {
            await services.GetRequiredService<IObjectStorage>().PutAsync(key, content, "application/pdf", cancellationToken);
        }

        var attached = await documents.AttachPdfAsync(document.Id, key, cancellationToken);
        return attached.IsSuccess ? Result.Success<string?>(key) : Result.Failure<string?>(attached.Error);
    }

    /// <summary>Por tenant y por mes del documento, para poder aplicar retención y permisos por prefijo.</summary>
    internal static string ObjectKey(Guid tenantId, string store, Document document) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"tenants/{tenantId:N}/{store}/{document.DocumentType}/{document.DocumentDate:yyyy/MM}/{document.Id:N}.pdf");

    [LoggerMessage(EventId = 7001, Level = LogLevel.Warning,
        Message = "No hay motor de documentos para el esquema {Store}; no se genera el PDF de {DocumentId}.")]
    private static partial void LogUnknownStore(ILogger logger, string store, Guid documentId);
}

/// <summary>Handler de Wolverine en Erp.Worker: un PDF por documento emitido. Si falla, Wolverine reintenta.</summary>
public static class DocumentPdfHandler
{
    public static async Task Handle(DocumentIssued message, DocumentPdfGenerator generator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(generator);
        var generated = await generator.GenerateAsync(message.DocumentId, message.Store, cancellationToken);
        if (generated.IsFailure)
        {
            // Lo publicó una transacción confirmada: si no aparece es un error, no una condición de negocio.
            throw new InvalidOperationException($"No se pudo generar el PDF de {message.DocumentId}: {generated.Error.Code}.");
        }
    }
}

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

    /// <summary>Sin líneas ni impuestos.</summary>
    Task<Document?> FindHeaderAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Documentos emitidos de una empresa con fecha entre esos días, anulados incluidos, con sus líneas e impuestos. Solo para leer.</summary>
    /// <param name="types">Tipos de documento; <c>null</c> = todos.</param>
    Task<IReadOnlyList<Document>> ListIssuedAsync(
        Guid companyId, IReadOnlyCollection<string>? types, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Anota en el documento dónde quedó guardado su PDF.</summary>
    /// <param name="replace">Si no, un documento que ya tiene PDF conserva el suyo.</param>
    Task<Result> AttachPdfAsync(Guid id, string objectKey, bool replace, CancellationToken cancellationToken);

    /// <summary>Aplica una transición fiscal; si el documento ya está en su estado final, no hace nada.</summary>
    Task<Result> MoveFiscalAsync(Guid id, string transition, string? reason, CancellationToken cancellationToken);

    /// <summary>Vuelve al estado con que se emite, para transmitirlo otra vez.</summary>
    Task<Result> ReopenFiscalAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Un módulo que guarda documentos en su esquema.</summary>
internal sealed record DocumentStoreRegistration(string Store, Type EngineType);

internal sealed class DocumentStores(IEnumerable<DocumentStoreRegistration> registrations, IServiceProvider services)
{
    /// <summary>Los de todos los módulos.</summary>
    public IEnumerable<IDocumentStore> All => registrations.OrderBy(r => r.Store, StringComparer.Ordinal).Select(Open);

    public IDocumentStore? Find(string store) =>
        registrations.FirstOrDefault(r => r.Store == store) is { } registration
            ? Open(registration)
            : null;

    private IDocumentStore Open(DocumentStoreRegistration registration) => (IDocumentStore)services.GetRequiredService(registration.EngineType);
}

/// <summary>
/// Genera el PDF de un documento emitido: plantilla → HTML → PDF (Gotenberg) → almacenamiento de objetos, y guarda dónde
/// quedó. Corre en Erp.Worker al recibir <see cref="DocumentIssued"/>, nunca en la transacción de emisión. Idempotente: si
/// el documento ya tiene PDF no hace nada (el mensaje puede llegar más de una vez).
/// <para>
/// Un documento electrónico tiene después otra versión, con el código del organismo, que reemplaza a la primera (ADR-0030).
/// </para>
/// </summary>
public sealed partial class DocumentPdfGenerator(
    IServiceProvider services,
    DocumentHtmlRenderer renderer,
    IDocumentCurrencies currencies,
    ITenantContext tenant,
    IOptions<DocumentPdfOptions> options,
    ILogger<DocumentPdfGenerator> logger)
{
    /// <summary>Versión de un documento electrónico ya validado.</summary>
    public const string FiscalVersion = "fiscal";

    /// <summary>Genera el PDF de un documento emitido y lo guarda. Si esa versión ya está, no la rehace.</summary>
    /// <param name="version"><c>null</c> = la primera, al emitir; otra reemplaza a la que haya.</param>
    /// <returns>Dónde quedó; <c>null</c> si la generación está apagada.</returns>
    public async Task<Result<string?>> GenerateAsync(Guid documentId, string store, string? version, CancellationToken cancellationToken)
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

        var key = ObjectKey(
            tenant.TenantId ?? throw new InvalidOperationException("El PDF se genera en el alcance de un tenant."), store, document, version);
        if (document.PdfObjectKey is { } existing && (version is null || existing == key))
        {
            return Result.Success<string?>(existing);
        }

        var decimals = (await currencies.FindAsync(document.CurrencyCode, cancellationToken))?.Currency.DecimalPlaces ?? 2;
        var html = await renderer.RenderAsync(document, TranslationCatalog.DefaultLanguage, decimals, cancellationToken);
        var pdf = await services.GetRequiredService<IHtmlToPdfConverter>().ConvertAsync(html, cancellationToken);
        using (var content = new MemoryStream(pdf, writable: false))
        {
            await services.GetRequiredService<IObjectStorage>().PutAsync(key, content, "application/pdf", cancellationToken);
        }

        var attached = await documents.AttachPdfAsync(document.Id, key, version is not null, cancellationToken);
        return attached.IsSuccess ? Result.Success<string?>(key) : Result.Failure<string?>(attached.Error);
    }

    /// <summary>Un PDF ya guardado; <c>null</c> si el archivo no está.</summary>
    public async Task<byte[]?> ReadAsync(string objectKey, CancellationToken cancellationToken)
    {
        await using var content = await services.GetRequiredService<IObjectStorage>().GetAsync(objectKey, cancellationToken);
        if (content is null)
        {
            return null;
        }

        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        return copy.ToArray();
    }

    /// <summary>Por tenant y por mes del documento, para poder aplicar retención y permisos por prefijo.</summary>
    internal static string ObjectKey(Guid tenantId, string store, Document document, string? version = null) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"tenants/{tenantId:N}/{store}/{document.DocumentType}/{document.DocumentDate:yyyy/MM}/{document.Id:N}{(version is null ? "" : "-" + version)}.pdf");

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
        var generated = await generator.GenerateAsync(message.DocumentId, message.Store, null, cancellationToken);
        if (generated.IsFailure)
        {
            // Lo publicó una transacción confirmada: si no aparece es un error, no una condición de negocio.
            throw new InvalidOperationException($"No se pudo generar el PDF de {message.DocumentId}: {generated.Error.Code}.");
        }
    }
}

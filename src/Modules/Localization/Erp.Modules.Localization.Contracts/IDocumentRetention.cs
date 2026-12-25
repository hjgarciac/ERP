namespace Erp.Modules.Localization.Contracts;

/// <summary>
/// Cuánto se conservan los documentos de una empresa según su país. Es para el proceso que los archiva: no comprueba permisos.
/// </summary>
public interface IDocumentRetention
{
    /// <summary>Plazo de un tipo de documento.</summary>
    /// <param name="documentDate">Fecha del documento: decide qué plazo regía.</param>
    /// <returns><c>null</c> si el país no lo define o la empresa no tiene paquete: ese documento no se archiva ni se borra.</returns>
    Task<DocumentRetentionPeriod?> FindAsync(Guid companyId, string documentType, DateOnly documentDate, CancellationToken cancellationToken);
}

/// <summary>Plazo de conservación de un documento.</summary>
/// <param name="KeepUntil">Último día en que hay que conservarlo. Se cuenta desde el cierre del año del documento, para no quedarse corto.</param>
public sealed record DocumentRetentionPeriod(int Years, DateOnly KeepUntil);

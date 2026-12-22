using Erp.Localization.Abstractions.Companies;

namespace Erp.Localization.Abstractions.Documents;

/// <summary>Documento que se va a imprimir.</summary>
public sealed record PrintTemplateRequest(ActivePackage? Package, Guid CompanyId, string DocumentType, string FiscalStatus);

/// <summary>
/// Plantilla de impresión (Liquid) de un documento. La genérica usa las semillas <c>templates/{tipo}.liquid</c> del paquete;
/// si nadie responde se usa la neutral del motor.
/// </summary>
public interface IPrintTemplateProvider
{
    /// <returns><c>null</c> si no tiene plantilla para ese documento.</returns>
    Task<string?> FindAsync(PrintTemplateRequest request, CancellationToken cancellationToken);
}

internal sealed class NoPrintTemplates : IPrintTemplateProvider
{
    public Task<string?> FindAsync(PrintTemplateRequest request, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}

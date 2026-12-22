using System.Text.Json;
using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>Plantilla que la empresa tiene de su paquete; si aún no se le han aplicado los datos, la del paquete instalado.</summary>
internal sealed class SeededPrintTemplates(LocalizationDbContext db, LocalizationRegistry registry) : IPrintTemplateProvider
{
    public async Task<string?> FindAsync(PrintTemplateRequest request, CancellationToken cancellationToken)
    {
        if (request.Package is not { } active)
        {
            return null;
        }

        var data = await db.ExecuteInTenantTransactionAsync(
            ct => db.Items.AsNoTracking()
                .Where(i => i.CompanyId == request.CompanyId && i.Package == active.Code &&
                    i.Kind == PackageItemKinds.Template && i.Code == request.DocumentType)
                .Select(i => i.Data)
                .FirstOrDefaultAsync(ct),
            cancellationToken);
        if (data is null)
        {
            return registry.Find(active.Code)?.DataAt(active.Version).Templates.FirstOrDefault(t => t.DocumentType == request.DocumentType)?.Content;
        }

        using var json = JsonDocument.Parse(data);
        return json.RootElement.GetProperty("content").GetString();
    }
}

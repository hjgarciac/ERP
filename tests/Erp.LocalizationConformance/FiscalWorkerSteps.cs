using Dapper;
using Erp.Documents.Issuing;
using Erp.IntegrationTests.Support;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.LocalizationConformance;

/// <summary>Lo que hace el worker con los documentos electrónicos, paso a paso y sin esperas.</summary>
internal static class FiscalWorkerSteps
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Solo un tenant de prueba puede usar el simulador.</summary>
    public static async Task MarkAsTestAsync(ConformanceApi api, ConformanceCompany company, bool isTest = true)
    {
        await using var connection = new NpgsqlConnection(api.Database.CatalogOwnerConnectionString);
        await connection.ExecuteAsync("UPDATE platform.tenant SET is_test = @isTest WHERE id = @TenantId", new { isTest, company.Stock.TenantId });
    }

    /// <summary>Atiende la prueba de conexión que ya pidió una persona.</summary>
    public static Task TestConnectionAsync(ConformanceApi api, ConformanceCompany company, Guid id)
    {
        var message = api.Api.Published.Events.OfType<FiscalConnectionTestRequested>().Last(e => e.ConnectionId == id);
        return company.InTenantAsync((tenant, scopes) => FiscalConnectionTestHandler.Handle(message, tenant, scopes, Ct));
    }

    /// <summary>Atiende el aviso de un documento.</summary>
    public static Task TransmitAsync(ConformanceCompany company, Guid documentId, string store = "sales") =>
        company.InTenantAsync((tenant, scopes) => FiscalDocumentHandler.Handle(new FiscalDocumentIssued(documentId, store), tenant, scopes, Ct));

    /// <summary>Atiende el último aviso de entregar un documento.</summary>
    public static async Task DeliverAsync(ConformanceApi api, ConformanceCompany company, Guid documentId)
    {
        var id = await company.Stock.ScalarAsync<Guid>(
            "SELECT id FROM localization.fiscal_delivery WHERE document_id = @documentId ORDER BY id DESC LIMIT 1", new { documentId });
        var message = api.Api.Published.Events.OfType<FiscalDeliveryRequested>().Last(e => e.DeliveryId == id);
        await company.InTenantAsync((tenant, scopes) => FiscalDeliveryHandler.Handle(message, tenant, scopes, Ct));
    }

    /// <summary>La pasada periódica de las entregas.</summary>
    public static Task RunDeliveriesAsync(ConformanceApi api, ConformanceCompany company) => RunIfPendingAsync<FiscalDeliverer>(api, company);

    /// <summary>La pasada periódica.</summary>
    public static Task RunAsync(ConformanceApi api, ConformanceCompany company) => RunIfPendingAsync<FiscalTransmitter>(api, company);

    /// <summary>Como el worker, que no visita los tenants sin trabajo.</summary>
    private static async Task RunIfPendingAsync<TWork>(ConformanceApi api, ConformanceCompany company)
        where TWork : FiscalWork
    {
        if (await PendingWork.IsPendingAsync<TWork>(api.Api.Services, company.Stock.TenantId))
        {
            await api.Api.Services.GetRequiredService<TWork>().RunAsync(company.Stock.TenantId, Ct);
        }
    }

    /// <summary>Hace como si ya hubiera pasado la espera.</summary>
    public static Task<int?> HurryAsync(ConformanceCompany company, int failingForMinutes = 0) => company.Stock.ScalarAsync<int?>(
        """
        UPDATE localization.fiscal_submission
           SET next_attempt_at = now() - interval '1 second', failing_since = failing_since - make_interval(mins => @failingForMinutes)
         WHERE next_attempt_at IS NOT NULL
        RETURNING 1
        """,
        new { failingForMinutes });

    /// <summary>Lo mismo con las entregas.</summary>
    public static Task<int?> HurryDeliveriesAsync(ConformanceCompany company) => company.Stock.ScalarAsync<int?>(
        "UPDATE localization.fiscal_delivery SET next_attempt_at = now() - interval '1 second' WHERE next_attempt_at IS NOT NULL RETURNING 1");
}

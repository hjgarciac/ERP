using Dapper;
using Erp.Documents.Issuing;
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

    /// <summary>La pasada periódica.</summary>
    public static Task RunAsync(ConformanceApi api, ConformanceCompany company) =>
        api.Api.Services.GetRequiredService<FiscalTransmitter>().RunAsync(company.Stock.TenantId, Ct);

    /// <summary>Hace como si ya hubiera pasado la espera.</summary>
    public static Task<int?> HurryAsync(ConformanceCompany company, int failingForMinutes = 0) => company.Stock.ScalarAsync<int?>(
        """
        UPDATE localization.fiscal_submission
           SET next_attempt_at = now() - interval '1 second', failing_since = failing_since - make_interval(mins => @failingForMinutes)
         WHERE next_attempt_at IS NOT NULL
        RETURNING 1
        """,
        new { failingForMinutes });
}

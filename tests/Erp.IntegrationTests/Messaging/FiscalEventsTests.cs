using Dapper;
using Erp.BuildingBlocks.Messaging;
using Erp.Documents.Issuing;
using Erp.IntegrationTests.Support;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Localization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Messaging;

/// <summary>Los avisos de la transmisión fiscal llegan por el outbox al worker, que los atiende en el tenant que los publicó.</summary>
[Collection(MessagingCollection.Name)]
public sealed class FiscalEventsTests(MessagingFixture messaging)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_worker_advances_the_document_and_tests_the_connection()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var db = scope.ServiceProvider.GetRequiredService<LocalizationDbContext>();
        var events = scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>();
        var now = DateTimeOffset.UtcNow;
        // Una empresa que no existe: basta para saber que el worker llegó hasta el paso de transmitir.
        var submission = FiscalSubmission.Create(Guid.NewGuid(), Guid.NewGuid(), "sales", Guid.NewGuid(), "sales.invoice", "FV-1", now, 1, now.AddMinutes(-1));
        db.FiscalSubmissions.Add(submission);
        events.Publish(new FiscalDocumentIssued(submission.DocumentId, submission.Store));
        events.Publish(new FiscalConnectionTestRequested(await SeedConnectionAsync(db, tenant)));
        await db.SaveChangesAsync(Ct);

        await using var connection = await messaging.Postgres.OpenAppConnectionAsync(tenant);
        var (status, tested) = (string.Empty, false);
        for (var attempt = 0; attempt < 150 && (status != FiscalSubmissionStates.Blocked || !tested); attempt++)
        {
            await Task.Delay(200, Ct);
            status = await connection.ExecuteScalarAsync<string>("SELECT status FROM localization.fiscal_submission") ?? string.Empty;
            tested = await connection.ExecuteScalarAsync<bool>("SELECT tested_at IS NOT NULL FROM localization.fiscal_connection");
        }

        (status, tested).ShouldBe((FiscalSubmissionStates.Blocked, true));
    }

    private async Task<Guid> SeedConnectionAsync(LocalizationDbContext db, Guid tenant)
    {
        var structure = await Organization.OrganizationTestData.CreateStructureAsync(messaging.Postgres.AppServices, tenant);
        var connection = CompanyFiscalConnection.Create(
            structure.Company, "co", "simulated", FiscalEnvironment.Simulated, FiscalContracts.Default, "{}", null);
        db.FiscalConnections.Add(connection);
        return connection.Id;
    }
}

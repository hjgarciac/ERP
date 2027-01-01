using Erp.IntegrationTests.Support;
using Erp.Modules.Purchasing.Infrastructure;
using Erp.Modules.Rules.Infrastructure;
using Erp.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Documents;

/// <summary>El modelo compartido de documentos se migra en cada módulo: un cambio en él exige una migración en todos.</summary>
public sealed class DocumentMigrationTests(PostgresFixture fixture)
{
    [Fact]
    public async Task The_migrations_match_the_model()
    {
        await using var scope = fixture.CreateScope(Guid.CreateVersion7());

        foreach (var context in new DbContext[]
                 {
                     scope.ServiceProvider.GetRequiredService<SalesDbContext>(),
                     scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(),
                     scope.ServiceProvider.GetRequiredService<RulesDbContext>(),
                 })
        {
            context.Database.HasPendingModelChanges().ShouldBeFalse($"{context.GetType().Name}: falta generar una migración para cambios del modelo.");
        }
    }
}

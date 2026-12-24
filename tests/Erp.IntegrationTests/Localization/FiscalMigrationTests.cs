using Erp.IntegrationTests.Support;
using Erp.Modules.Localization.Infrastructure;
using Erp.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Localization;

public sealed class FiscalMigrationTests(PostgresFixture fixture)
{
    [Fact]
    public async Task The_migrations_match_the_model()
    {
        await using var scope = fixture.CreateScope(Guid.CreateVersion7());

        scope.ServiceProvider.GetRequiredService<LocalizationDbContext>().Database.HasPendingModelChanges()
            .ShouldBeFalse("Falta generar una migración para cambios del modelo.");
        scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.HasPendingModelChanges()
            .ShouldBeFalse("Falta generar una migración para cambios del modelo.");
    }
}

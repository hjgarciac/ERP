using Microsoft.EntityFrameworkCore;

namespace Erp.BuildingBlocks.Persistence;

internal sealed class ModuleDatabase<TContext>(TContext context) : IModuleDatabase
    where TContext : ModuleDbContext
{
    public string Schema => context.Schema;

    public async Task<IReadOnlyList<string>> GetPendingMigrationsAsync(CancellationToken cancellationToken) =>
        [.. await context.Database.GetPendingMigrationsAsync(cancellationToken)];

    public Task MigrateAsync(CancellationToken cancellationToken) => context.Database.MigrateAsync(cancellationToken);
}

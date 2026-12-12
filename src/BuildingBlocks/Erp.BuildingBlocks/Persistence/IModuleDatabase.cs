namespace Erp.BuildingBlocks.Persistence;

/// <summary>Base de datos (esquema) de un módulo; la usa <c>Erp.Migrator</c> para aplicar migraciones.</summary>
public interface IModuleDatabase
{
    string Schema { get; }

    Task<IReadOnlyList<string>> GetPendingMigrationsAsync(CancellationToken cancellationToken);

    Task MigrateAsync(CancellationToken cancellationToken);
}

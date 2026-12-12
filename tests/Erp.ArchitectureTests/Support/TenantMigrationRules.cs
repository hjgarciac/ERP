using System.Reflection;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Erp.ArchitectureTests.Support;

/// <summary>
/// Regla de multi-tenancy sobre migraciones: toda tabla que una migración crea con <c>tenant_id</c> (o a la que le
/// agrega esa columna) debe, en la misma migración, activar y forzar RLS y crear una política con USING y WITH CHECK
/// sobre <c>app.tenant_id</c> (lo que hace <see cref="RowLevelSecurity.EnableTenantRowLevelSecurity"/>).
/// </summary>
internal static class TenantMigrationRules
{
    public const string TenantColumn = "tenant_id";

    public static IReadOnlyList<string> FindTenantTablesWithoutPolicy(Assembly assembly, Func<Type, bool>? filter = null)
    {
        var violations = new List<string>();
        foreach (var type in assembly.GetTypes().Where(t =>
                     typeof(Migration).IsAssignableFrom(t) && !t.IsAbstract && (filter?.Invoke(t) ?? true)))
        {
            var migration = (Migration)Activator.CreateInstance(type, nonPublic: true)!;
            var operations = migration.UpOperations;
            var sql = operations.OfType<SqlOperation>().Select(o => o.Sql).ToList();
            foreach (var (schema, table) in TenantTables(operations))
            {
                var qualified = $"\"{schema}\".\"{table}\"";
                var missing = Missing(sql, qualified).ToList();
                if (missing.Count > 0)
                {
                    violations.Add($"{type.Name}: {qualified} sin {string.Join(", ", missing)}");
                }
            }
        }

        return violations;
    }

    private static IEnumerable<(string? Schema, string Table)> TenantTables(IEnumerable<MigrationOperation> operations)
    {
        foreach (var operation in operations)
        {
            switch (operation)
            {
                case CreateTableOperation create when create.Columns.Any(c => c.Name == TenantColumn):
                    yield return (create.Schema, create.Name);
                    break;
                case AddColumnOperation add when add.Name == TenantColumn:
                    yield return (add.Schema, add.Table);
                    break;
            }
        }
    }

    private static IEnumerable<string> Missing(IReadOnlyList<string> sql, string qualified)
    {
        var onTable = sql.Where(s => s.Contains(qualified, StringComparison.Ordinal)).ToList();
        if (!onTable.Any(s => s.Contains("ENABLE ROW LEVEL SECURITY", StringComparison.OrdinalIgnoreCase)))
        {
            yield return "ENABLE ROW LEVEL SECURITY";
        }

        if (!onTable.Any(s => s.Contains("FORCE ROW LEVEL SECURITY", StringComparison.OrdinalIgnoreCase) &&
                              !s.Contains("NO FORCE", StringComparison.OrdinalIgnoreCase)))
        {
            yield return "FORCE ROW LEVEL SECURITY";
        }

        if (!onTable.Any(s => s.StartsWith("CREATE POLICY", StringComparison.OrdinalIgnoreCase) &&
                              s.Contains("USING (", StringComparison.OrdinalIgnoreCase) &&
                              s.Contains("WITH CHECK (", StringComparison.OrdinalIgnoreCase) &&
                              s.Contains(RowLevelSecurity.TenantSetting, StringComparison.Ordinal)))
        {
            yield return "política de tenant (USING + WITH CHECK sobre app.tenant_id)";
        }
    }
}

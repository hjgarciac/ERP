using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Erp.BuildingBlocks.Maintenance;

/// <summary>
/// Tablas particionadas por mes (UTC). Una migración crea la tabla con <c>PARTITION BY RANGE (columna timestamptz)</c> y
/// llama a <see cref="EnableMonthlyPartitions"/>; desde ahí el mantenimiento crea sus particiones por adelantado en cada
/// base, sin tocar código. No hay partición DEFAULT a propósito: ocultaría un mantenimiento detenido y obligaría a
/// mover filas para crear la del mes. Sin partición, el INSERT falla; por eso se crean con meses de margen.
/// </summary>
public static class MonthlyPartitioning
{
    /// <summary>Meses futuros con partición creada, además del actual y del anterior.</summary>
    public const int DefaultMonthsAhead = 3;

    public const string EnsureFunction = "infra.ensure_monthly_partitions";

    /// <summary>Comentario que marca una tabla como particionada por mes.</summary>
    private const string Marker = "erp:partition=monthly";

    /// <summary>
    /// Crea la función de mantenimiento. Es <c>SECURITY DEFINER</c> (dueño: el rol del migrador) porque el rol de la
    /// aplicación no tiene DDL: puede pedir que se creen las particiones que faltan y nada más. La nueva tabla se crea
    /// suelta y luego se adjunta: <c>ATTACH</c> no bloquea las escrituras, <c>CREATE ... PARTITION OF</c> sí.
    /// </summary>
    internal static void CreatePartitionFunction(this MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql($"""
            CREATE FUNCTION {EnsureFunction}(months_ahead integer) RETURNS integer
            LANGUAGE plpgsql
            SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            SET timezone = 'UTC'
            SET lock_timeout = '5s'
            AS $function$
            DECLARE
              parent record;
              month_start timestamptz;
              partition_path text;
              created integer := 0;
            BEGIN
              IF months_ahead IS NULL OR months_ahead NOT BETWEEN 0 AND 24 THEN
                RAISE EXCEPTION 'months_ahead debe estar entre 0 y 24' USING ERRCODE = 'invalid_parameter_value';
              END IF;

              -- Varios workers pueden ejecutarla a la vez: uno crea y los demás encuentran todo hecho.
              PERFORM pg_advisory_xact_lock(hashtext('{EnsureFunction}'));

              FOR parent IN
                SELECT n.nspname AS schema_name, c.relname AS table_name,
                       EXISTS (SELECT 1 FROM pg_attribute a
                                WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped) AS has_tenant
                  FROM pg_class c
                  JOIN pg_namespace n ON n.oid = c.relnamespace
                 WHERE c.relkind = 'p'
                   AND c.relowner = (SELECT oid FROM pg_roles WHERE rolname = current_user)
                   AND obj_description(c.oid, 'pg_class') = '{Marker}'
                 ORDER BY 1, 2
              LOOP
                IF length(parent.table_name) > 55 THEN
                  RAISE EXCEPTION 'El nombre de % es demasiado largo para sus particiones', parent.table_name;
                END IF;

                FOR offset_months IN -1 .. months_ahead LOOP
                  month_start := date_trunc('month', now()) + make_interval(months => offset_months);
                  partition_path := format('%I.%I', parent.schema_name, parent.table_name || '_' || to_char(month_start, 'YYYYMM'));
                  CONTINUE WHEN to_regclass(partition_path) IS NOT NULL;

                  EXECUTE format('CREATE TABLE %s (LIKE %I.%I INCLUDING ALL)', partition_path, parent.schema_name, parent.table_name);
                  IF parent.has_tenant THEN
                    -- RLS no se hereda al consultar la partición directamente.
                    EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY', partition_path);
                    EXECUTE format('ALTER TABLE %s FORCE ROW LEVEL SECURITY', partition_path);
                    EXECUTE format(
                      'CREATE POLICY {RowLevelSecurity.PolicyName} ON %1$s USING (tenant_id = %2$s) WITH CHECK (tenant_id = %2$s)',
                      partition_path,
                      $policy${RowLevelSecurity.TenantExpression}$policy$);
                  END IF;

                  EXECUTE format(
                    'ALTER TABLE %I.%I ATTACH PARTITION %s FOR VALUES FROM (%L) TO (%L)',
                    parent.schema_name, parent.table_name, partition_path, month_start, month_start + interval '1 month');
                  created := created + 1;
                END LOOP;
              END LOOP;

              RETURN created;
            END
            $function$;
            """);

    /// <summary>
    /// Marca la tabla (ya creada con <c>PARTITION BY RANGE</c>) para el mantenimiento mensual y crea sus primeras
    /// particiones. Si tiene <c>tenant_id</c>, active antes RLS con <see cref="RowLevelSecurity.EnableTenantRowLevelSecurity"/>.
    /// </summary>
    public static void EnableMonthlyPartitions(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"COMMENT ON TABLE \"{schema}\".\"{table}\" IS '{Marker}';");
        migrationBuilder.Sql($"SELECT {EnsureFunction}({DefaultMonthsAhead});");
    }
}

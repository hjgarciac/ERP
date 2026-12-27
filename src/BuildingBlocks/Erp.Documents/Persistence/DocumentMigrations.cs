using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Erp.Documents.Persistence;

/// <summary>
/// Lo que la migración de un módulo con documentos agrega después de crear las tablas de <see cref="DocumentModel"/>: RLS
/// por tenant en las cinco y la inmutabilidad en la base de datos (defensa en profundidad del dominio). Un documento emitido
/// solo cambia de estado, motivo, anulación y PDF; sus líneas, impuestos y vínculos ya no se insertan, cambian ni borran, y
/// él mismo no se puede eliminar.
/// </summary>
public static class DocumentMigrations
{
    /// <summary>Código SQLSTATE del error que lanza la base de datos al intentar cambiar un documento emitido.</summary>
    public const string ImmutableSqlState = "P0001";

    /// <summary>Texto del error, igual al código de <c>DocumentErrors.NotEditable</c>.</summary>
    public const string ImmutableMessage = "documents.not_editable";

    /// <summary>Columnas que un documento emitido todavía puede cambiar.</summary>
    public static readonly IReadOnlyList<string> MutableAfterIssue =
        ["status", "fiscal_status", "status_reason", "voided_at", "pdf_object_key", "pdf_generated_at", "updated_at", "updated_by"];

    public static void AddDocumentGuards(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        foreach (var table in DocumentModel.Tables)
        {
            migrationBuilder.EnableTenantRowLevelSecurity(schema, table);
        }

        var mutable = string.Join(", ", MutableAfterIssue.Select(c => $"'{c}'"));
        migrationBuilder.Sql(
            $$"""
            CREATE OR REPLACE FUNCTION "{{schema}}".document_guard() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.issued_at IS NOT NULL AND (
                   TG_OP = 'DELETE' OR
                   (to_jsonb(NEW) - ARRAY[{{mutable}}]) IS DISTINCT FROM (to_jsonb(OLD) - ARRAY[{{mutable}}])) THEN
                RAISE EXCEPTION USING ERRCODE = '{{ImmutableSqlState}}', MESSAGE = '{{ImmutableMessage}}',
                  DETAIL = format('El documento %s ya se emitió.', OLD.id);
              END IF;
              RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
            END $$;
            """);
        migrationBuilder.CreateDocumentPartGuard(schema);
        migrationBuilder.Sql(
            $"""
            CREATE TRIGGER document_immutable BEFORE UPDATE OR DELETE ON "{schema}".{DocumentModel.DocumentTable}
              FOR EACH ROW EXECUTE FUNCTION "{schema}".document_guard();
            """);
        foreach (var table in new[] { DocumentModel.LineTable, DocumentModel.LineTaxTable, DocumentModel.TaxTable, DocumentModel.LinkTable })
        {
            migrationBuilder.Sql(
                $"""
                CREATE TRIGGER {table}_immutable BEFORE INSERT OR UPDATE OR DELETE ON "{schema}".{table}
                  FOR EACH ROW EXECUTE FUNCTION "{schema}".document_part_guard();
                """);
        }
    }

    /// <summary>
    /// Función del control de líneas, impuestos y vínculos; la reemplaza si ya existe. Corre por cada fila que se guarda, así que busca el
    /// documento por su clave: con las dos filas (<c>OLD</c> y <c>NEW</c>) en un solo <c>OR</c>, PostgreSQL podía recorrer todos los
    /// documentos del tenant por cada línea.
    /// </summary>
    public static void CreateDocumentPartGuard(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        migrationBuilder.Sql(
            $$"""
            CREATE OR REPLACE FUNCTION "{{schema}}".document_part_guard() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE
              issued boolean := false;
            BEGIN
              IF TG_OP <> 'INSERT' THEN
                issued := EXISTS (SELECT 1 FROM "{{schema}}".document d
                                   WHERE d.tenant_id = OLD.tenant_id AND d.id = OLD.document_id AND d.issued_at IS NOT NULL);
              END IF;
              -- Al actualizar, solo si la fila cambia de documento hay otro que mirar.
              IF NOT issued AND (TG_OP = 'INSERT' OR (TG_OP = 'UPDATE' AND NEW.document_id <> OLD.document_id)) THEN
                issued := EXISTS (SELECT 1 FROM "{{schema}}".document d
                                   WHERE d.tenant_id = NEW.tenant_id AND d.id = NEW.document_id AND d.issued_at IS NOT NULL);
              END IF;
              IF issued THEN
                RAISE EXCEPTION USING ERRCODE = '{{ImmutableSqlState}}', MESSAGE = '{{ImmutableMessage}}',
                  DETAIL = format('La tabla %s pertenece a un documento ya emitido.', TG_TABLE_NAME);
              END IF;
              RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
            END $$;
            """);
    }

    public static void DropDocumentGuards(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        foreach (var table in DocumentModel.Tables.Skip(1))
        {
            migrationBuilder.Sql($"""DROP TRIGGER IF EXISTS {table}_immutable ON "{schema}".{table};""");
        }

        migrationBuilder.Sql($"""DROP TRIGGER IF EXISTS document_immutable ON "{schema}".{DocumentModel.DocumentTable};""");
        migrationBuilder.Sql($"""DROP FUNCTION IF EXISTS "{schema}".document_part_guard();""");
        migrationBuilder.Sql($"""DROP FUNCTION IF EXISTS "{schema}".document_guard();""");
        foreach (var table in DocumentModel.Tables)
        {
            migrationBuilder.DisableTenantRowLevelSecurity(schema, table);
        }
    }
}

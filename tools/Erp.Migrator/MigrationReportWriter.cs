namespace Erp.Migrator;

/// <summary>Tabla legible del resultado para la consola.</summary>
public static class MigrationReportWriter
{
    public static void Write(MigrationReport report, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        output.WriteLine();
        output.WriteLine($"{"BASE",-20} {"ESTADO",-8} {"INTENTOS",8}  {"VERSIÓN",-45} PENDIENTES");
        foreach (var database in report.Databases)
        {
            var pending = database.Schemas.Sum(s => s.Pending.Count);
            output.WriteLine(
                $"{database.Database,-20} {(database.Succeeded ? "ok" : "ERROR"),-8} {database.Attempts,8}  {database.Version ?? "-",-45} {pending}");
            foreach (var schema in database.Schemas)
            {
                output.WriteLine($"    {schema.Schema,-16} aplicadas {schema.Applied,3}  nuevas {schema.AppliedNow.Count,3}  pendientes {schema.Pending.Count,3}");
                foreach (var migration in schema.Pending)
                {
                    output.WriteLine($"      - {migration}");
                }
            }

            if (database.Error is not null)
            {
                output.WriteLine($"    error: {database.Error}");
            }
        }

        output.WriteLine();
        output.WriteLine(report.Succeeded ? "Resultado: OK" : "Resultado: CON ERRORES");
    }
}

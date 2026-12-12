using System.Reflection;
using System.Text.RegularExpressions;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Erp.ArchitectureTests.Support;

/// <summary>
/// Migraciones compatibles hacia atrás (expand/contract): mientras se migra sigue atendiendo la versión anterior, así que
/// nada de lo que usa puede desaparecer, cambiar de nombre o volverse más estricto, salvo en una migración marcada con
/// <see cref="ContractMigrationAttribute"/>. El SQL escrito a mano se revisa por texto: es una red, no una demostración.
/// </summary>
internal static partial class MigrationCompatibilityRules
{
    public static IReadOnlyList<string> FindIncompatible(Assembly assembly, Func<Type, bool>? filter = null) =>
    [
        .. assembly.GetTypes()
            .Where(t => typeof(Migration).IsAssignableFrom(t) && !t.IsAbstract && (filter?.Invoke(t) ?? true))
            .Where(t => string.IsNullOrWhiteSpace(t.GetCustomAttribute<ContractMigrationAttribute>()?.Reason))
            .SelectMany(t => ((Migration)Activator.CreateInstance(t, nonPublic: true)!).UpOperations
                .Select(Describe).OfType<string>().Select(problem => $"{t.Name}: {problem}")),
    ];

    private static string? Describe(MigrationOperation operation) => operation switch
    {
        DropTableOperation o => $"borra la tabla {o.Schema}.{o.Name}",
        DropColumnOperation o => $"borra la columna {o.Schema}.{o.Table}.{o.Name}",
        DropSchemaOperation o => $"borra el esquema {o.Name}",
        RenameTableOperation o => $"renombra la tabla {o.Schema}.{o.Name}",
        RenameColumnOperation o => $"renombra la columna {o.Schema}.{o.Table}.{o.Name}",
        AddColumnOperation { IsNullable: false, DefaultValue: null, DefaultValueSql: null, ComputedColumnSql: null } o =>
            $"agrega la columna obligatoria sin valor por defecto {o.Schema}.{o.Table}.{o.Name}",
        AlterColumnOperation o when o.OldColumn.IsNullable && !o.IsNullable => $"vuelve obligatoria {o.Schema}.{o.Table}.{o.Name}",
        AlterColumnOperation o when o.OldColumn.ColumnType != o.ColumnType => $"cambia el tipo de {o.Schema}.{o.Table}.{o.Name}",
        SqlOperation o when IncompatibleSql().Match(o.Sql) is { Success: true } match => $"SQL «{Spaces().Replace(match.Value, " ")}»",
        _ => null,
    };

    [GeneratedRegex(
        """
        \bDROP\s+(TABLE|COLUMN|SCHEMA)\b[^;,]*
        | \bRENAME\s+(TO|COLUMN|CONSTRAINT)\b[^;,]*
        | \bTRUNCATE\b[^;,]*
        | \bALTER\s+COLUMN\s+\S+\s+(SET\s+NOT\s+NULL|(SET\s+DATA\s+)?TYPE\b)[^;,]*
        | \bADD\s+COLUMN\b(?![^;,]*\bDEFAULT\b)[^;,]*\bNOT\s+NULL\b[^;,]*
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex IncompatibleSql();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

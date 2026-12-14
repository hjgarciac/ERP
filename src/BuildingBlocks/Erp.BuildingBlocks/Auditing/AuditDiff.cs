using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.BuildingBlocks.Persistence;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Erp.BuildingBlocks.Auditing;

/// <summary>Campos cambiados de una entidad rastreada por EF Core, tal como quedan en la base.</summary>
internal static class AuditDiff
{
    private const string Redacted = "***";

    private static readonly HashSet<string> IgnoredProperties = new(StringComparer.Ordinal)
    {
        AuditColumns.CreatedAt, AuditColumns.CreatedBy, AuditColumns.UpdatedAt, AuditColumns.UpdatedBy,
        OptimisticConcurrency.VersionProperty, nameof(ITenantOwned.TenantId),
    };

    /// <summary>JSON de cambios, o <c>null</c> si la entidad no cambió ningún campo relevante.</summary>
    public static string? Compute(EntityEntry entry)
    {
        if (entry.ComplexCollections.Any())
        {
            throw new NotSupportedException(
                $"La auditoría no admite la colección compleja de {entry.Metadata.DisplayName()}: use una entidad o ExcludeFromAudit.");
        }

        var changes = new JsonObject();
        foreach (var property in Flatten(entry.Properties, entry.ComplexProperties))
        {
            if (!IgnoredProperties.Contains(property.Metadata.Name) &&
                !property.Metadata.IsPrimaryKey() &&
                !property.IsTemporary &&
                // Lo calcula la base a partir de las demás: no es un cambio de nadie.
                property.Metadata.GetComputedColumnSql() is null &&
                Change(entry.State, property) is { } change)
            {
                changes[property.Metadata.GetColumnName()] = change;
            }
        }

        // Un alta o una baja se registran aunque la entidad solo tenga clave.
        return changes.Count > 0 || entry.State != EntityState.Modified ? changes.ToJsonString() : null;
    }

    /// <summary>Clave primaria sin el tenant; en claves compuestas, los valores separados por <c>|</c>.</summary>
    public static string EntityId(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey()
            ?? throw new NotSupportedException($"{entry.Metadata.DisplayName()} no tiene clave: no se puede auditar.");
        var values = new List<string>(key.Properties.Count);
        foreach (var property in key.Properties.Where(p => p.Name != nameof(ITenantOwned.TenantId)))
        {
            var current = entry.Property(property);
            if (current.IsTemporary)
            {
                throw new NotSupportedException(
                    $"{entry.Metadata.DisplayName()} recibe su clave de la base al insertar, después de escribir la auditoría: " +
                    "use UUID v7 o ExcludeFromAudit.");
            }

            values.Add(Convert.ToString(current.CurrentValue, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
        }

        return string.Join('|', values);
    }

    private static JsonObject? Change(EntityState state, PropertyEntry property)
    {
        if (state == EntityState.Modified &&
            (!property.IsModified || property.Metadata.GetValueComparer().Equals(property.OriginalValue, property.CurrentValue)))
        {
            return null;
        }

        var change = new JsonObject();
        if (state != EntityState.Added)
        {
            change["old"] = ToJson(property.Metadata, property.OriginalValue);
        }

        if (state != EntityState.Deleted)
        {
            change["new"] = ToJson(property.Metadata, property.CurrentValue);
        }

        // Altas y bajas: los campos vacíos no aportan nada.
        return state != EntityState.Modified && change.All(v => v.Value is null) ? null : change;
    }

    private static JsonNode? ToJson(IProperty property, object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (property.IsAuditSensitive())
        {
            return Redacted;
        }

        var stored = property.GetTypeMapping().Converter is { } converter ? converter.ConvertToProvider(value) : value;
        return stored is null ? null : JsonSerializer.SerializeToNode(stored, stored.GetType());
    }

    private static IEnumerable<PropertyEntry> Flatten(IEnumerable<PropertyEntry> properties, IEnumerable<ComplexPropertyEntry> complexProperties) =>
        properties.Concat(complexProperties.SelectMany(c => Flatten(c.Properties, c.ComplexProperties)));
}

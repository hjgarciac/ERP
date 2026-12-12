using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Platform.Contracts.Usage;

/// <summary>Consumos del tenant que se miden cada mes.</summary>
public static class UsageMetrics
{
    /// <summary>Documentos fiscales emitidos en el mes.</summary>
    public const string FiscalDocuments = "fiscal_documents";

    /// <summary>Usuarios distintos que usaron el ERP en el mes. Lo alimenta el módulo de identidad.</summary>
    public const string ActiveUsers = "active_users";

    /// <summary>Bytes almacenados. No empieza de cero cada mes: es el nivel alcanzado.</summary>
    public const string Storage = "storage_bytes";
}

/// <summary>
/// Un módulo consumió algo que se mide. Se publica con el cambio que lo causa (p. ej. al emitir un documento fiscal), así que
/// cuenta una vez y solo si el cambio se guardó. Medir nunca bloquea: solo registra y avisa.
/// </summary>
/// <param name="Metric"><see cref="UsageMetrics.FiscalDocuments"/> o <see cref="UsageMetrics.Storage"/>.</param>
/// <param name="Amount">Unidades que se suman; negativas si se libera almacenamiento.</param>
/// <param name="OccurredAt">Decide el mes, en UTC.</param>
public sealed record UsageRecorded(string Metric, long Amount, DateTimeOffset OccurredAt) : IIntegrationEvent;

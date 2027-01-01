using Erp.Modules.Localization.Domain;

namespace Erp.Modules.Localization.Application;

/// <summary>Conexiones y transmisiones guardadas del tenant actual.</summary>
internal interface IFiscalStore
{
    /// <summary>
    /// Una transacción con las conexiones de la empresa bloqueadas para los demás; guarda al terminar. Si dos activan a la vez, la
    /// segunda ve lo que hizo la primera.
    /// </summary>
    Task<T> ExecuteForCompanyAsync<T>(Guid companyId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);

    /// <summary>Lo mismo con la transmisión de un documento. Es el mismo candado que toma su anulación.</summary>
    Task<T> ExecuteForDocumentAsync<T>(Guid documentId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);

    /// <summary>De la más nueva a la más vieja.</summary>
    Task<List<CompanyFiscalConnection>> ListConnectionsAsync(Guid companyId, CancellationToken cancellationToken);

    Task<CompanyFiscalConnection?> FindConnectionAsync(Guid id, CancellationToken cancellationToken);

    Task<CompanyFiscalConnection?> FindActiveConnectionAsync(Guid companyId, CancellationToken cancellationToken);

    void Add(CompanyFiscalConnection connection);

    /// <summary>Exige que nadie la haya cambiado desde la versión que vio el usuario.</summary>
    void ExpectVersion(CompanyFiscalConnection connection, uint version);

    /// <summary>Última ronda del documento.</summary>
    Task<FiscalSubmission?> FindLatestAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Número de control de esos documentos. Los que no lo tienen no vienen.</summary>
    Task<IReadOnlyDictionary<Guid, string>> FindControlNumbersAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken);

    void Add(FiscalSubmission submission);

    /// <summary>Las que siguen esperando un envío o un resultado, por estado.</summary>
    Task<List<FiscalQueueStatus>> MeasureQueueAsync(CancellationToken cancellationToken);

    /// <summary>Las que ya les toca, primero la que más espera.</summary>
    Task<List<Guid>> ListDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Toma una transmisión hasta <paramref name="until"/>; solo la consigue un worker.
    /// </summary>
    /// <returns><c>null</c> si no le toca todavía o la tomó otro.</returns>
    Task<FiscalSubmission?> ClaimAsync(Guid id, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken);

    Task<FiscalSubmission?> FindSubmissionAsync(Guid id, CancellationToken cancellationToken);

    void Add(FiscalDelivery delivery);

    Task<FiscalDelivery?> FindDeliveryAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>La última entrega del documento.</summary>
    Task<FiscalDelivery?> FindLatestDeliveryAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Las entregas que ya les toca, primero la que más espera.</summary>
    Task<List<Guid>> ListDueDeliveriesAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>Lo mismo que <see cref="ClaimAsync"/>, y borra el error del intento anterior.</summary>
    Task<FiscalDelivery?> ClaimDeliveryAsync(Guid id, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>Guarda, salvo que otro proceso se haya adelantado.</summary>
    /// <returns><c>false</c> si alguien cambió la fila desde que se leyó: no se guardó nada.</returns>
    Task<bool> TrySaveAsync(CancellationToken cancellationToken);
}

/// <summary>Cifra las credenciales de una conexión.</summary>
internal interface IFiscalSecretProtector
{
    string Protect(IReadOnlyDictionary<string, string> secrets);

    /// <summary>Descifra lo que devolvió <see cref="Protect"/>.</summary>
    /// <returns><c>null</c> si no se pueden leer (llave perdida, dato dañado).</returns>
    IReadOnlyDictionary<string, string>? Unprotect(string protectedSecrets);
}

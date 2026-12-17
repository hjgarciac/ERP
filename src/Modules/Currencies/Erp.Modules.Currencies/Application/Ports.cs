using Erp.Modules.Currencies.Domain;

namespace Erp.Modules.Currencies.Application;

/// <summary>Monedas habilitadas y tipos de tasa del tenant actual.</summary>
internal interface ICurrencySettingsRepository
{
    Task<IReadOnlyList<EnabledCurrency>> ListCurrenciesAsync(CancellationToken cancellationToken);

    Task<EnabledCurrency?> FindCurrencyAsync(string code, CancellationToken cancellationToken);

    void Add(EnabledCurrency currency);

    Task<IReadOnlyList<RateType>> ListRateTypesAsync(CancellationToken cancellationToken);

    void Add(RateType type);

    uint GetRowVersion(object entity);

    void ExpectRowVersion(object entity, uint rowVersion);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>En una transacción y de uno en uno por tenant: si no, dos altas simultáneas superarían el límite del plan.</summary>
    Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

/// <summary>Tasas del tenant actual. «Vigente» es la que ninguna otra reemplaza; puede ser una anulación.</summary>
internal interface IExchangeRateRepository
{
    Task<ExchangeRate?> FindAsync(Guid rateId, CancellationToken cancellationToken);

    Task<bool> IsCurrentAsync(Guid rateId, CancellationToken cancellationToken);

    Task<ExchangeRate?> FindCurrentAsync(RateSlot slot, CancellationToken cancellationToken);

    /// <summary>La última vigente y sin anular hasta esa fecha y hora, en cualquiera de los dos sentidos.</summary>
    Task<ExchangeRate?> FindLatestAsync(
        string from, string to, string rateType, DateOnly date, TimeOnly time, CancellationToken cancellationToken);

    /// <summary>Las vigentes entre dos fechas valor, también las anuladas.</summary>
    Task<IReadOnlyList<ExchangeRate>> ListCurrentAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Sentidos en los que ya hay tasas sin anular: moneda de origen, de destino y tipo.</summary>
    Task<IReadOnlySet<(string From, string To, string RateType)>> ListDirectionsAsync(CancellationToken cancellationToken);

    void Add(ExchangeRate rate);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>En una transacción y de uno en uno por tenant: las comprobaciones entre tasas no las cubre ningún índice.</summary>
    Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

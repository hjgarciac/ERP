namespace Erp.Modules.Parties.Contracts;

/// <summary>
/// Cuánto crédito tiene usado un cliente. La implementará el módulo de cartera; mientras no exista, nadie debe nada.
/// </summary>
public interface IPartyCreditUsage
{
    /// <summary>Saldo pendiente del cliente, expresado en esa moneda (ISO 4217).</summary>
    Task<decimal> GetUsedAsync(Guid partyId, string currency, CancellationToken cancellationToken);
}

/// <summary>Listas de precios que se pueden asignar a un cliente. La implementará el módulo que las tenga; hasta entonces no hay.</summary>
public interface IPriceListDirectory
{
    Task<IReadOnlyList<PriceListRef>> ListAsync(CancellationToken cancellationToken);
}

public sealed record PriceListRef(Guid Id, string Name);

/// <summary>
/// Municipios de un país, que aporta su paquete de localización. Sin uno registrado para el país de la dirección, el código se
/// guarda como se escribió.
/// </summary>
public interface IMunicipalityDirectory
{
    /// <summary>ISO 3166-1, dos letras.</summary>
    string Country { get; }

    /// <summary>Nombre del municipio; <c>null</c> si el código no existe.</summary>
    string? FindName(string code);
}

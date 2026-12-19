namespace Erp.Modules.Receivables.Contracts;

/// <summary>
/// Crédito de un cliente para quien vende. No comprueba permisos: ya lo hizo quien llama. Lo implementará el módulo de cartera
/// (P23); mientras tanto, el módulo que lo necesita registra uno provisional con <c>TryAdd</c>.
/// </summary>
public interface ICustomerCreditApi
{
    /// <summary><c>null</c> si el cliente no tiene límite de crédito: se le puede vender a crédito sin tope.</summary>
    Task<CustomerCredit?> GetAsync(Guid customerId, CancellationToken cancellationToken);
}

/// <summary>Límite y lo que el cliente ya tiene comprometido, en la moneda del límite.</summary>
/// <param name="Exposure">Saldo pendiente más lo comprometido en documentos abiertos.</param>
public sealed record CustomerCredit(decimal Limit, string Currency, decimal Exposure)
{
    /// <summary>Negativo si ya debe más que el límite.</summary>
    public decimal Available => Limit - Exposure;

    /// <summary>Si un documento más por <paramref name="amount"/> (en <see cref="Currency"/>) cabe en el límite.</summary>
    public bool Allows(decimal amount) => amount <= Available;
}

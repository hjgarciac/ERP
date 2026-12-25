using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;

namespace Erp.Modules.Parties.Application;

/// <summary>Terceros del tenant actual. Lo que devuelve queda en seguimiento, para cambiarlo.</summary>
internal interface IPartyRepository
{
    Task<Party?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Party>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<PartyRole>> ListRolesAsync(Guid partyId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PartyContact>> ListContactsAsync(Guid partyId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PartyAddress>> ListAddressesAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>Todo el historial, del inicio más reciente al más antiguo.</summary>
    Task<IReadOnlyList<PartyTaxEntry>> ListTaxAttributesAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>Los de varios terceros, solo para leer.</summary>
    Task<IReadOnlyList<PartyTaxEntry>> ListTaxAttributesAsync(IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    /// <summary>
    /// Si otro tercero que <paramref name="companyId"/> ve ya tiene ese tipo y número: los comunes y los suyos. Con
    /// <c>null</c>, cualquiera del tenant.
    /// </summary>
    Task<bool> IsIdentificationTakenAsync(
        PartyIdentification identification, Guid? companyId, Guid? exceptId, CancellationToken cancellationToken);

    void Add(object entity);

    uint GetRowVersion(object entity);

    void ExpectRowVersion(object entity, uint rowVersion);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>En una transacción, de una en una por <paramref name="resource"/> dentro del tenant.</summary>
    Task<T> ExecuteExclusivelyAsync<T>(string resource, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);

    /// <summary>Espera el turno de otro recurso dentro de la transacción en curso.</summary>
    Task LockAsync(string resource, CancellationToken cancellationToken);
}

using Erp.Localization.Abstractions.Parties;

namespace Erp.Modules.Parties.Contracts;

/// <summary>Terceros del tenant actual. No comprueba permisos: es para procesos de otros módulos, que ya los comprobaron.</summary>
public interface IPartiesApi
{
    /// <summary><c>null</c> si no existe.</summary>
    Task<PartySummary?> FindAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>
    /// Nombre e identificación de varios terceros en una sola consulta: para listas que muestran de quién es cada fila. Los que no
    /// existen no vienen.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, PartyName>> GetNamesAsync(IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    /// <summary>Los atributos fiscales que regían en esa fecha, uno por clave como mucho.</summary>
    /// <param name="partyId">Tercero.</param>
    /// <param name="date">Fecha del documento, en la zona horaria de la sucursal.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<IReadOnlyList<PartyTaxAttributeValue>> GetTaxAttributesAsync(Guid partyId, DateOnly date, CancellationToken cancellationToken);

    /// <summary>
    /// Todos los atributos fiscales de varios terceros, con sus fechas, en una sola consulta: para procesos que leen muchos documentos
    /// de fechas distintas. Quien no tiene ninguno no viene.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<PartyTaxAttributeValue>>> ListTaxAttributesAsync(
        IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    /// <summary><c>null</c> si no es un cliente activo o no tiene límite definido.</summary>
    Task<PartyCredit?> GetCreditAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>Lista de precios asignada; <c>null</c> si no es un cliente activo o no tiene una propia.</summary>
    Task<Guid?> GetPriceListIdAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>
    /// Vendedor asignado; <c>null</c> si no es un cliente activo o no tiene uno. No dice si ese vendedor sigue activo: se comprueba
    /// con <see cref="FindAsync"/>.
    /// </summary>
    Task<Guid?> GetSalespersonIdAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>
    /// Días de plazo de pago que tiene el tercero en ese papel (<see cref="PartyRoles.Customer"/> o <see cref="PartyRoles.Supplier"/>);
    /// <c>null</c> si no lo tiene activo o no tiene plazo definido. 0 = contado.
    /// </summary>
    Task<int?> GetPaymentTermDaysAsync(Guid partyId, string role, CancellationToken cancellationToken);

    /// <summary>
    /// A dónde se le envían sus documentos: el correo del contacto principal o, si no tiene, el del primer contacto activo que lo
    /// tenga. <c>null</c> si no hay ninguno.
    /// </summary>
    Task<string?> FindDocumentEmailAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>
    /// La dirección que va en sus documentos: la principal o, si no tiene, la primera activa. <c>null</c> si no hay ninguna.
    /// </summary>
    Task<string?> FindDocumentAddressAsync(Guid partyId, CancellationToken cancellationToken);
}

/// <summary>Lo que otros módulos necesitan saber de un tercero.</summary>
/// <param name="CompanyId">Empresa a la que pertenece; <c>null</c> = común a todas.</param>
/// <param name="Roles">Los que tiene activos (<see cref="PartyRoles"/>).</param>
public sealed record PartySummary(
    Guid Id,
    Guid? CompanyId,
    PartyKind Kind,
    PartyIdentification Identification,
    string DisplayName,
    bool IsActive,
    IReadOnlyList<string> Roles);

/// <summary>Cómo se muestra un tercero en una lista: su nombre y su identificación.</summary>
public sealed record PartyName(Guid Id, string DisplayName, PartyIdentification Identification);

/// <summary>Atributo fiscal de un tercero durante unas fechas.</summary>
/// <param name="Id">Identifica el valor exacto: el documento lo guarda. Un valor nunca cambia; se cierra y se registra otro.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
public sealed record PartyTaxAttributeValue(Guid Id, string Key, string Value, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>Crédito de un cliente. <see cref="Available"/> es negativo si debe más que el límite.</summary>
public sealed record PartyCredit(decimal Limit, string Currency, decimal Used)
{
    public decimal Available => Limit - Used;
}

/// <summary>Papeles que puede tener un tercero, varios a la vez.</summary>
public static class PartyRoles
{
    public const string Customer = "customer";
    public const string Supplier = "supplier";
    public const string Employee = "employee";
    public const string Carrier = "carrier";

    /// <summary>Se puede asignar como vendedor de un cliente.</summary>
    public const string Salesperson = "salesperson";

    public static IReadOnlyList<string> All { get; } = [Customer, Supplier, Employee, Carrier, Salesperson];
}

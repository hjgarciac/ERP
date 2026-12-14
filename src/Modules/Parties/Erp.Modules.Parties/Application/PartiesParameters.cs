using Erp.BuildingBlocks.Parameters;

namespace Erp.Modules.Parties.Application;

public static class PartiesParameters
{
    /// <summary>Un solo maestro para todas las empresas del tenant.</summary>
    public const string Shared = "tenant";

    /// <summary>Cada empresa lleva sus propios terceros.</summary>
    public const string PerCompany = "company";

    /// <summary>
    /// Dónde es única una identificación y, con ello, a quién pertenece un tercero nuevo. Cambiarlo no toca los que ya existen.
    /// </summary>
    public static readonly Parameter<string> Uniqueness =
        ParameterDefinition.Choice("parties.identification.uniqueness", Shared, ParameterLevel.Tenant, Shared, PerCompany);
}

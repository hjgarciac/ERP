using Erp.Localization.Abstractions.Companies;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

/// <summary>Paquete de país instalado, visto desde una empresa que lo quiere activar.</summary>
internal interface IInstalledPackage
{
    string Code { get; }

    string Version { get; }

    /// <summary>País de las empresas que pueden usarlo.</summary>
    string Country { get; }

    /// <summary>Comprueba la identificación y los campos del país con esa versión de sus datos, y los devuelve en su forma canónica.</summary>
    Result<CompanyFiscalData> Validate(CompanyFiscalData data, string version);
}

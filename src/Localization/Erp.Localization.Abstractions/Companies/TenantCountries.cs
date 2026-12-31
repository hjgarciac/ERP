using Erp.Localization.Abstractions.Packages;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Localization.Abstractions.Companies;

/// <summary>
/// De qué países se ofrecen opciones (identificaciones, categorías, atributos, fuentes) al tenant actual: los de sus empresas.
/// Los paquetes son de toda la instalación, así que sin esto un tenant vería los datos de países donde no trabaja.
/// </summary>
public interface ITenantCountries
{
    Task<OfferedCountries> GetAsync(CancellationToken cancellationToken);
}

/// <summary>Países con paquete instalado que se ofrecen y que no. Lo que ya está asignado se conserva aunque deje de ofrecerse.</summary>
public sealed class OfferedCountries
{
    private readonly HashSet<string> _hidden;

    private OfferedCountries(IEnumerable<string> hidden) => _hidden = new HashSet<string>(hidden, StringComparer.Ordinal);

    /// <summary>Si se ofrece una opción de ese país.</summary>
    /// <param name="country">País de la opción; <c>null</c> = de ninguno, se ofrece siempre.</param>
    public bool Include(string? country) => country is null || !_hidden.Contains(country);

    /// <summary>
    /// Los de las empresas del tenant. Si ninguna es de un país con paquete, todos: aún no se sabe dónde trabaja. Un paquete en
    /// vista previa solo cuenta si una empresa lo tiene activo.
    /// </summary>
    internal static OfferedCountries For(IReadOnlyCollection<PackageManifest> installed, IReadOnlyCollection<CompanyProfile> companies)
    {
        var offered = installed
            .Where(m => companies.Any(c => m.Preview ? c.Package?.Code == m.Code : c.Country == m.Country))
            .Select(m => m.Country)
            .ToHashSet(StringComparer.Ordinal);
        if (offered.Count == 0)
        {
            offered.UnionWith(installed.Where(m => !m.Preview).Select(m => m.Country));
        }

        return new OfferedCountries(installed.Select(m => m.Country).Where(c => !offered.Contains(c)));
    }

    /// <summary>Con un solo país instalado, la respuesta no depende de las empresas y no hace falta leerlas.</summary>
    internal static bool DependsOnCompanies(IReadOnlyCollection<PackageManifest> installed) =>
        installed.Any(m => m.Preview) || installed.Select(m => m.Country).Distinct(StringComparer.Ordinal).Count() > 1;
}

/// <summary>Lee las empresas una vez por petición o mensaje: una importación pregunta en cada fila.</summary>
internal sealed class TenantCountries(IServiceProvider services, LocalizationRegistry registry) : ITenantCountries
{
    private OfferedCountries? _offered;

    public async Task<OfferedCountries> GetAsync(CancellationToken cancellationToken)
    {
        if (_offered is null)
        {
            PackageManifest[] installed = [.. registry.Packages.Select(p => p.Manifest)];
            _offered = OfferedCountries.For(
                installed,
                OfferedCountries.DependsOnCompanies(installed)
                    ? await services.GetRequiredService<ICompanyProfiles>().ListAsync(cancellationToken)
                    : []);
        }

        return _offered;
    }
}

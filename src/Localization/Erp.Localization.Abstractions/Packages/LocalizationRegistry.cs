using Erp.Localization.Abstractions.Companies;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>Una extensión que un paquete aportó.</summary>
/// <param name="Package">Código del paquete.</param>
/// <param name="Point">Interfaz que implementa.</param>
/// <param name="Implementation">Clase del paquete.</param>
public sealed record PackageExtension(string Package, Type Point, Type Implementation);

/// <summary>
/// Paquetes instalados y lo que cada uno extiende. Se construye al arrancar: si un paquete es incompatible o le falta una
/// dependencia, el proceso no arranca.
/// </summary>
public sealed class LocalizationRegistry
{
    private readonly Dictionary<string, LocalizationPackage> _byCode = new(StringComparer.Ordinal);

    public LocalizationRegistry(IEnumerable<LocalizationPackage> packages, IEnumerable<PackageExtension> extensions)
        : this(packages, extensions, CoreVersion.Current)
    {
    }

    internal LocalizationRegistry(
        IEnumerable<LocalizationPackage> packages, IEnumerable<PackageExtension> extensions, SemanticVersion core)
    {
        foreach (var package in packages.OrderBy(p => p.Manifest.Code, StringComparer.Ordinal))
        {
            var manifest = package.Manifest;
            if (!_byCode.TryAdd(manifest.Code, package))
            {
                throw new PackageException($"El paquete '{manifest.Code}' está instalado dos veces.");
            }

            if (manifest.MinCoreVersion > core)
            {
                throw new PackageException(
                    $"El paquete '{manifest.Code}' {manifest.Version} necesita el núcleo {manifest.MinCoreVersion} y este es {core}.");
            }
        }

        foreach (var manifest in _byCode.Values.Select(p => p.Manifest))
        {
            foreach (var dependency in manifest.Dependencies)
            {
                if (!_byCode.TryGetValue(dependency.Code, out var found) || found.Manifest.Version < dependency.MinVersion)
                {
                    throw new PackageException(
                        $"El paquete '{manifest.Code}' necesita '{dependency.Code}' {dependency.MinVersion} o posterior.");
                }
            }

            EnsureAcyclic(manifest.Code, []);
        }

        Packages = [.. _byCode.Values];
        Extensions = [.. extensions];
    }

    /// <summary>Por código.</summary>
    public IReadOnlyList<LocalizationPackage> Packages { get; }

    public IReadOnlyList<PackageExtension> Extensions { get; }

    /// <summary><c>null</c> si no está instalado.</summary>
    public LocalizationPackage? Find(string code) => _byCode.GetValueOrDefault(code);

    /// <summary>País del paquete que aportó esa implementación; <c>null</c> si no es de ninguno.</summary>
    public string? CountryOf<T>(T extension)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(extension);
        return Extensions.FirstOrDefault(e => e.Point == typeof(T) && e.Implementation == extension.GetType()) is { } found
            ? Find(found.Package)?.Manifest.Country
            : null;
    }

    /// <summary>Datos del paquete de una empresa en la versión que tiene activa; ninguno si no tiene paquete.</summary>
    public PackageData DataOf(CompanyProfile company)
    {
        ArgumentNullException.ThrowIfNull(company);
        return company.Package is { } active && Find(active.Code) is { } package ? package.DataAt(active.Version) : PackageData.Empty;
    }

    /// <summary>
    /// Datos de las reglas de impuestos que salen de los atributos fiscales de una empresa en una fecha, por su
    /// <see cref="Taxes.TaxRuleInputs">nombre en las reglas</see>. Lo que la empresa no tenga ese día no aparece.
    /// </summary>
    public IReadOnlyDictionary<string, string> CompanyTaxInputs(CompanyProfile company, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(company);
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in DataOf(company).FiscalAttributes.Where(a => a.Scope == FiscalAttributeScope.Company && a.TaxInput is not null))
        {
            if (company.Fiscal.AttributeOn(attribute.Code, date) is { } value)
            {
                inputs[attribute.TaxInput!] = value;
            }
        }

        return inputs;
    }

    private void EnsureAcyclic(string code, List<string> path)
    {
        if (path.Contains(code, StringComparer.Ordinal))
        {
            throw new PackageException($"Dependencias en círculo entre paquetes: {string.Join(" → ", path)} → {code}.");
        }

        path.Add(code);
        foreach (var dependency in _byCode[code].Manifest.Dependencies.Where(d => _byCode.ContainsKey(d.Code)))
        {
            EnsureAcyclic(dependency.Code, path);
        }

        path.RemoveAt(path.Count - 1);
    }
}

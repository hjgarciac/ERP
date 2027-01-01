using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Taxes;
using Erp.SharedKernel.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>
/// Da la extensión que rige para una empresa: la de su paquete o, si no lo tiene o no la trae, la genérica del núcleo. Es lo
/// único que usan los módulos; ninguno pregunta de qué país es una empresa.
/// </summary>
public interface ILocalizationExtensions
{
    /// <summary>La empresa con su paquete activo; <c>null</c> si no existe.</summary>
    Task<CompanyProfile?> FindCompanyAsync(Guid companyId, CancellationToken cancellationToken);

    /// <param name="package">Paquete de la empresa; <c>null</c> = ninguno.</param>
    /// <exception cref="DomainException"><see cref="LocalizationErrors.PackageNotInstalled"/>.</exception>
    T Get<T>(ActivePackage? package)
        where T : class;

    /// <summary>Todas las del paquete, para los puntos que admiten varias (reportes).</summary>
    IReadOnlyList<T> GetAll<T>(ActivePackage? package)
        where T : class;
}

internal sealed class KeyedLocalizationExtensions(IServiceProvider services, LocalizationRegistry registry) : ILocalizationExtensions
{
    public Task<CompanyProfile?> FindCompanyAsync(Guid companyId, CancellationToken cancellationToken) =>
        services.GetRequiredService<ICompanyProfiles>().FindAsync(companyId, cancellationToken);

    public T Get<T>(ActivePackage? package)
        where T : class
    {
        EnsureInstalled(package);
        return (package is null ? null : services.GetKeyedService<T>(package.Code)) ?? services.GetRequiredService<T>();
    }

    public IReadOnlyList<T> GetAll<T>(ActivePackage? package)
        where T : class
    {
        EnsureInstalled(package);
        return package is null ? [] : [.. services.GetKeyedServices<T>(package.Code)];
    }

    /// <summary>Con la genérica en su lugar, la empresa facturaría sin sus impuestos y nadie lo notaría.</summary>
    private void EnsureInstalled(ActivePackage? package)
    {
        if (package is not null && registry.Find(package.Code) is null)
        {
            throw new DomainException(LocalizationErrors.PackageNotInstalled.With("package", package.Code));
        }
    }
}

public static class LocalizationServiceCollectionExtensions
{
    /// <summary>Registro de paquetes, resolución por empresa e implementaciones genéricas. Idempotente.</summary>
    public static IServiceCollection AddErpLocalization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => new LocalizationRegistry(sp.GetServices<LocalizationPackage>(), sp.GetServices<PackageExtension>()));
        services.TryAddScoped<ILocalizationExtensions, KeyedLocalizationExtensions>();
        services.TryAddScoped<ITenantCountries, TenantCountries>();
        services.TryAddScoped<IWithholdingCertificates, WithholdingCertificates>();
        services.TryAddSingleton<IDocumentStatePolicy, NoFiscalStates>();
        services.TryAddScoped<ITaxRuleProvider, PackageTaxRules>();
        services.TryAddScoped<IAnnulmentPolicy, UntransmittedAnnulmentPolicy>();
        services.TryAddScoped<IPrintTemplateProvider, NoPrintTemplates>();
        services.TryAddScoped<IFiscalDocumentAdapter, NoFiscalAdapter>();
        services.TryAddScoped<IFiscalCalendar, SeededFiscalCalendar>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LocalizationStartup>());
        return services;
    }
}

/// <summary>Construye el registro al arrancar: un paquete incompatible detiene el proceso, no la primera factura.</summary>
internal sealed partial class LocalizationStartup(LocalizationRegistry registry, ILogger<LocalizationStartup> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var manifest in registry.Packages.Select(p => p.Manifest))
        {
            var extensions = registry.Extensions.Count(e => e.Package == manifest.Code);
            LogPackage(manifest.Code, manifest.Version, extensions);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Paquete de localización {Package} {Version} instalado con {Extensions} extensiones.")]
    private partial void LogPackage(string package, SemanticVersion version, int extensions);
}

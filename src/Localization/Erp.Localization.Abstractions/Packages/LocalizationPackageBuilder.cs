using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Parties;
using Erp.Localization.Abstractions.Rates;
using Erp.Localization.Abstractions.Taxes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>
/// Registra las extensiones de un paquete. Rigen solo para las empresas que lo tienen activo, salvo los tipos de
/// identificación y las fuentes de tasas: se ofrecen a todo tenant con una empresa en el país (<see cref="Companies.ITenantCountries"/>).
/// </summary>
public sealed class LocalizationPackageBuilder
{
    private readonly IServiceCollection _services;
    private readonly string _code;
    private readonly IConfiguration? _configuration;

    internal LocalizationPackageBuilder(IServiceCollection services, string code, IConfiguration? configuration = null) =>
        (_services, _code, _configuration) = (services, code, configuration);

    /// <summary>
    /// Ajustes de la instalación (direcciones, formatos) en <c>Localization:Packages:{código}:{section}</c>. Se validan al
    /// arrancar. Lo que cambia por empresa o por fecha no va aquí: es semilla.
    /// </summary>
    public LocalizationPackageBuilder AddOptions<T>(string section)
        where T : class
    {
        var options = _services.AddOptions<T>().ValidateDataAnnotations().ValidateOnStart();
        if (_configuration is not null)
        {
            options.Bind(_configuration.GetSection($"Localization:Packages:{_code}:{section}"));
        }

        return this;
    }

    /// <summary>Tipos de identificación del país y sus reglas.</summary>
    public LocalizationPackageBuilder AddPartyIdValidator<T>()
        where T : class, IPartyIdValidator
    {
        _services.AddSingleton<IPartyIdValidator, T>();
        return Record<IPartyIdValidator, T>();
    }

    /// <summary>Fuente automática de tasas de cambio. Puede pedir <see cref="IHttpClientFactory"/>.</summary>
    public LocalizationPackageBuilder AddExchangeRateProvider<T>()
        where T : class, IExchangeRateProvider
    {
        _services.AddHttpClient();
        _services.AddSingleton<IExchangeRateProvider, T>();
        return Record<IExchangeRateProvider, T>();
    }

    /// <summary>De dónde salen las reglas de impuestos. Casi nunca hace falta: la genérica usa las que trae el paquete.</summary>
    public LocalizationPackageBuilder UseTaxRules<T>()
        where T : class, ITaxRuleProvider => UseScoped<ITaxRuleProvider, T>();

    /// <summary>Estados fiscales de los documentos. Debe ser puro: se consulta al arrancar.</summary>
    public LocalizationPackageBuilder UseDocumentStates<T>()
        where T : class, IDocumentStatePolicy
    {
        Record<IDocumentStatePolicy, T>(single: true);
        _services.AddKeyedSingleton<IDocumentStatePolicy, T>(_code);
        return this;
    }

    /// <summary>Cuándo se anula y cuándo se acredita.</summary>
    public LocalizationPackageBuilder UseAnnulmentPolicy<T>()
        where T : class, IAnnulmentPolicy => UseScoped<IAnnulmentPolicy, T>();

    /// <summary>Plantillas de impresión que no se pueden dar como simple semilla.</summary>
    public LocalizationPackageBuilder UsePrintTemplates<T>()
        where T : class, IPrintTemplateProvider => UseScoped<IPrintTemplateProvider, T>();

    /// <summary>Documentos ante el organismo fiscal.</summary>
    public LocalizationPackageBuilder UseFiscalAdapter<T>()
        where T : class, IFiscalDocumentAdapter => UseScoped<IFiscalDocumentAdapter, T>();

    /// <summary>Vencimientos fiscales. Casi nunca hace falta: la genérica usa los de <c>fiscal-calendar.json</c>.</summary>
    public LocalizationPackageBuilder UseFiscalCalendar<T>()
        where T : class, IFiscalCalendar => UseScoped<IFiscalCalendar, T>();

    /// <summary>Un libro o reporte legal; puede haber varios. Si es una tabla, basta heredar de <see cref="SeededLegalReport"/>.</summary>
    public LocalizationPackageBuilder AddLegalReport<T>()
        where T : class, ILegalReport
    {
        _services.AddKeyedScoped<ILegalReport, T>(_code);
        return Record<ILegalReport, T>();
    }

    private LocalizationPackageBuilder UseScoped<TPoint, T>()
        where TPoint : class
        where T : class, TPoint
    {
        Record<TPoint, T>(single: true);
        _services.AddKeyedScoped<TPoint, T>(_code);
        return this;
    }

    private LocalizationPackageBuilder Record<TPoint, T>(bool single = false)
    {
        if (single && _services.Any(d => d.ImplementationInstance is PackageExtension e && e.Package == _code && e.Point == typeof(TPoint)))
        {
            throw new PackageException($"El paquete '{_code}' registra {typeof(TPoint).Name} dos veces.");
        }

        _services.AddSingleton(new PackageExtension(_code, typeof(TPoint), typeof(T)));
        return this;
    }
}

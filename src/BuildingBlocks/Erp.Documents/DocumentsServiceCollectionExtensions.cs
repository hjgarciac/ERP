using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Translations;
using Erp.Documents.Calculation;
using Erp.Documents.Fiscal;
using Erp.Documents.Issuing;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Rules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Documents;

public static class DocumentsServiceCollectionExtensions
{
    /// <summary>
    /// Motor de documentos sobre el DbContext de un módulo (que mapea el modelo con <c>ApplyDocumentModel</c>). Se usa
    /// pidiendo <see cref="DocumentEngine{TContext}"/>.
    /// </summary>
    public static IServiceCollection AddDocumentEngine<TContext>(this IServiceCollection services)
        where TContext : ModuleDbContext, IModuleSchema
    {
        services.AddErpDocuments();
        services.TryAddScoped<DocumentEngine<TContext>>();
        if (!services.Any(d => d.ImplementationInstance is DocumentStoreRegistration r && r.Store == TContext.SchemaName))
        {
            services.AddSingleton(new DocumentStoreRegistration(TContext.SchemaName, typeof(DocumentEngine<TContext>)));
        }

        return services;
    }

    /// <summary>
    /// Piezas comunes: tipos de documento, pasos del cálculo, calculadora genérica de impuestos y el tipo de reglas que usa.
    /// Idempotente. Los puertos (<see cref="IDocumentNumbering"/>, <see cref="IDocumentCurrencies"/>,
    /// <see cref="IBranchCalendar"/>, <see cref="IDocumentRuleEvaluator"/>) los registran los módulos dueños.
    /// </summary>
    public static IServiceCollection AddErpDocuments(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(DocumentsMarker)))
        {
            return services;
        }

        services.AddSingleton<DocumentsMarker>();
        services.AddErpLocalization();
        services.AddSingleton(sp =>
        {
            var generic = sp.GetRequiredService<IDocumentStatePolicy>();
            return new DocumentTypeRegistry(
                sp.GetServices<DocumentTypeRegistration>(),
                generic,
                sp.GetRequiredService<LocalizationRegistry>().Packages.Select(p => p.Manifest.Code)
                    .ToDictionary(code => code, code => sp.GetKeyedService<IDocumentStatePolicy>(code) ?? generic, StringComparer.Ordinal));
        });
        services.AddScoped<DocumentCalculator>();
        services.AddScoped<IDocumentCalculationStep, LineAmountStep>();
        services.AddScoped<IDocumentCalculationStep, LineDiscountStep>();
        services.AddScoped<IDocumentCalculationStep, TaxStep>();
        services.AddScoped<IDocumentCalculationStep, RoundingStep>();
        services.TryAddScoped<ITaxCalculator, RuleBasedTaxCalculator>();
        services.AddSingleton<RuleDefinition>(TaxRules.Definition);
        services.AddScoped<DocumentStores>();
        services.AddScoped(sp => new IssuedDocuments(sp.GetRequiredService<DocumentStores>(), sp.GetServices<ICorrectedDocumentSource>()));
        services.AddScoped<DocumentHtmlRenderer>();
        services.AddScoped<DocumentPdfGenerator>();
        services.AddOptions<DocumentPdfOptions>();
        services.AddTranslations(typeof(DocumentsServiceCollectionExtensions).Assembly);
        return services;
    }

    /// <summary>Generación de PDF en Erp.Worker: Gotenberg y almacenamiento de objetos, según la sección <c>Documents</c>.</summary>
    public static IServiceCollection AddErpDocumentsWorker(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddErpDocuments();
        services.AddOptions<DocumentPdfOptions>().Bind(configuration.GetSection(DocumentPdfOptions.SectionName))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddErpDocumentStorage(configuration);
        services.AddHttpClient<IHtmlToPdfConverter, GotenbergPdfConverter>((sp, http) =>
        {
            var pdf = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DocumentPdfOptions>>().Value;
            http.BaseAddress = pdf.GotenbergUrl;
            http.Timeout = TimeSpan.FromSeconds(pdf.TimeoutSeconds);
        });
        return services;
    }

    /// <summary>Almacenamiento de los archivos generados: Erp.Worker los guarda y Erp.Api los entrega a quien los puede ver.</summary>
    public static IServiceCollection AddErpDocumentStorage(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<ObjectStorageOptions>().Bind(configuration.GetSection(ObjectStorageOptions.SectionName))
            .ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton<IObjectStorage, S3ObjectStorage>();
        return services;
    }

    private sealed class DocumentsMarker;
}

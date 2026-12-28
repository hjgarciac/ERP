using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Mail;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Rendering;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Endpoints;
using Erp.Modules.Localization.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Localization;

/// <summary>
/// Aplica a cada empresa los datos del paquete de país que tiene activo (ADR-0028) y transmite sus documentos electrónicos con el
/// proveedor que haya elegido (ADR-0030). No conoce ningún país: solo lee los paquetes instalados.
/// </summary>
public sealed class LocalizationModule : IModule
{
    public const string ModuleName = "localization";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<LocalizationDbContext>(configuration);
        services.AddErpDocuments();
        services.AddErpLocalization();
        services.AddScoped<IPackageStore, PackageStore>();
        services.AddScoped<IPackageSeeder, PackageSeeder>();
        services.AddScoped<ITaxAttributeSource, PackageTaxAttributes>();
        services.RemoveAll<IPrintTemplateProvider>();
        services.AddScoped<IPrintTemplateProvider, SeededPrintTemplates>();
        AddFiscal(services, configuration.GetSection(FiscalOptions.SectionName));
        AddCompliance(services, configuration.GetSection(FiscalCalendarOptions.SectionName));
        AddAccess(services);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapFiscalEndpoints().MapComplianceEndpoints();

    /// <summary>Calendario fiscal, reportes legales, campos de impresión y conservación (ADR-0031).</summary>
    private static void AddCompliance(IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<FiscalCalendarOptions>().Bind(section)
            .Validate(o => o.IsValid, $"La sección {FiscalCalendarOptions.SectionName} no es válida.")
            .ValidateOnStart();
        services.AddScoped<IFiscalAlertStore, FiscalAlertStore>();
        services.AddScoped<FiscalCalendars>();
        services.AddSingleton<FiscalCalendarAlerts>();
        services.AddScoped<LegalReports>();
        services.AddScoped<IDocumentRetention, DocumentRetentions>();
        services.AddScoped<IDocumentPrintDataSource, PackagePrintData>();
        if (section.GetValue<bool>(nameof(FiscalCalendarOptions.Enabled)))
        {
            services.AddHostedService<FiscalCalendarPolling>();
        }
    }

    /// <summary>Conexión con el proveedor y transmisión de documentos electrónicos (ADR-0030).</summary>
    private static void AddFiscal(IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<FiscalOptions>().Bind(section)
            .Validate(o => o.IsValid, $"La sección {FiscalOptions.SectionName} no es válida.")
            .ValidateOnStart();
        services.AddScoped<IFiscalStore, FiscalStore>();
        services.AddScoped<FiscalQueries>();
        services.AddScoped<IFiscalStatusReport, FiscalStatusReport>();
        services.AddSingleton<IFiscalSecretProtector, FiscalSecretProtector>();
        services.AddScoped<FiscalConnectionOpener>();
        services.AddScoped<FiscalConnections>();
        services.AddScoped<FiscalDocumentReader>();
        services.AddScoped<FiscalSubmissions>();
        services.AddScoped<FiscalStep>();
        services.AddSingleton<FiscalTransmitter>();
        services.AddPendingTenants<FiscalTransmitter>(FiscalStore.QueuedSubmissionsSql);
        services.AddScoped<IDocumentTransitionEffect, CancelSubmissionEffect>();
        services.AddScoped<FiscalDeliveries>();
        services.AddScoped<FiscalDetails>();
        services.AddScoped<DeliveryStep>();
        services.AddSingleton<FiscalDeliverer>();
        services.AddPendingTenants<FiscalDeliverer>(FiscalStore.DueDeliveriesSql);
        services.AddSingleton<DeliveryMail>();
        services.AddScoped<IDocumentPrintDataSource, FiscalPrintData>();
        services.TryAddSingleton<IMailSender, NoMailSender>();
        if (section.GetValue<bool>(nameof(FiscalOptions.Enabled)))
        {
            services.AddHostedService<FiscalPolling<FiscalTransmitter>>();
            services.AddHostedService<FiscalPolling<FiscalDeliverer>>();
        }
    }

    private static void AddAccess(IServiceCollection services)
    {
        services.AddPermissions(
            ModuleName,
            Permission(FiscalPermissions.ConnectionRead, DefaultRoles.Accountant),
            Permission(FiscalPermissions.ConnectionManage),
            Permission(FiscalPermissions.DocumentRead, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(FiscalPermissions.DocumentResend, DefaultRoles.Accountant),
            Permission(FiscalPermissions.DocumentDeliver, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.Accountant),
            Permission(FiscalPermissions.CalendarRead, DefaultRoles.Accountant),
            Permission(FiscalPermissions.ReportExport, DefaultRoles.Accountant));
        services.AddMenuItems(
            ModuleName,
            typeof(LocalizationModule).Assembly,
            MenuItem("localization.fiscal_documents", MenuSections.General, 30, "send", "/fiscal/documents", FiscalPermissions.DocumentRead),
            MenuItem("localization.fiscal_calendar", MenuSections.General, 32, "calendar", "/fiscal/calendar", FiscalPermissions.CalendarRead),
            MenuItem("localization.legal_reports", MenuSections.General, 34, "file-text", "/fiscal/reports", FiscalPermissions.ReportExport),
            MenuItem("localization.fiscal_connections", MenuSections.Administration, 95, "plug", "/admin/fiscal-connections", FiscalPermissions.ConnectionRead));
    }

    private static PermissionDefinition Permission(string name, params string[] roles) =>
        new(name, "permissions." + name, FiscalPermissions.PlanFeature) { DefaultRoles = roles };

    private static MenuItemDefinition MenuItem(string code, string parent, int order, string icon, string route, string permission) =>
        new(code, order, icon) { Parent = parent, Route = route, Permission = permission, Feature = FiscalPermissions.PlanFeature };
}

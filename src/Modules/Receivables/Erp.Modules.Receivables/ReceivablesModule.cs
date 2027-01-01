using Erp.BuildingBlocks.Accounting;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Receivables.Endpoints;
using Erp.Modules.Receivables.Infrastructure;
using Erp.Modules.Rules.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Receivables;

/// <summary>
/// Cartera y cuentas por pagar: saldos por documento y tercero, recibos y egresos, aplicación, diferencia en cambio,
/// revaluación de cierre y exportación contable (ADR-0027).
/// </summary>
public sealed class ReceivablesModule : IModule
{
    public const string ModuleName = ReceivablesNames.Module;

    private const string Section = "receivables.section";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ReceivablesDbContext>(configuration);
        services.AddDocumentTypes(
            Name, new DocumentTypeDefinition(ReceivablesNames.Receipt), new DocumentTypeDefinition(ReceivablesNames.Disbursement));

        services.AddErpLocalization();
        services.AddScoped<ILedgerWriters, LedgerWriters>();
        services.AddScoped<LedgerRates>();
        services.AddScoped<Allocator>();
        services.AddScoped<PaymentsService>();
        services.AddScoped<ApplicationsService>();
        services.AddScoped<RevaluationsService>();
        services.AddScoped<AccountingExport>();
        services.AddScoped<ExportLayouts>();
        services.AddScoped<ReceivablesQueries>();
        services.AddScoped<ICashStore, CashStore>();
        services.AddScoped<CashDesk>();
        services.AddScoped<CashQueries>();
        services.AddScoped<IWithholdingStore, WithholdingStore>();
        services.AddScoped<WithholdingsService>();
        services.AddScoped<WithholdingQueries>();
        services.AddScoped<IFiscalCertificateSource, ReceivedCertificateSource>();
        services.AddScoped<IAgingReport, AgingReport>();
        services.AddAccountingSource<ReceivablesAccountingSource>();

        // Lo que otros módulos registraron como provisional (con TryAdd) mientras no existía la cartera.
        services.RemoveAll<IReceivablesLedger>().AddScoped<IReceivablesLedger, ReceivablesLedger>();
        services.RemoveAll<IPartyCreditUsage>().AddScoped<IPartyCreditUsage, ReceivablesCreditUsage>();
        services.RemoveAll<IDocumentReceiptsApi>().AddScoped<IDocumentReceiptsApi, DocumentReceipts>();
        services.RemoveAll<IInvoicePaymentsApi>().AddScoped<IInvoicePaymentsApi, ReceivablesInvoicePayments>();

        services.AddParameters(Name, ReceivablesParameters.All);
        services.AddRuleDefinitions(Name, PaymentTaxRules.Definition);
        services.AddPermissions(
            Name,
            Permission(ReceivablesPermissions.ReceivableRead, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.PayableRead, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.ReceiptRead, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.ReceiptCreate, DefaultRoles.Cashier, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.DisbursementRead, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.DisbursementCreate, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.ApplicationCreate, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.WithholdingRead, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.WithholdingCreate, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.WithholdingVoid, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.RevaluationRead, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.RevaluationCreate, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.AccountingExport, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.AccountingConfigure, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.CashRegisterRead, DefaultRoles.Cashier, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.CashRegisterManage),
            Permission(ReceivablesPermissions.CashSessionRead, DefaultRoles.Accountant),
            Permission(ReceivablesPermissions.CashSessionOperate, DefaultRoles.Cashier),
            Permission(ReceivablesPermissions.CashSessionReview, DefaultRoles.Accountant));
        services.AddMenuItems(
            Name,
            typeof(ReceivablesModule).Assembly,
            new MenuItemDefinition(Section, 170, "wallet"),
            new MenuItemDefinition("receivables.receivable", 10, "hand-coins")
            {
                Parent = Section, Route = "/receivables/receivable", Permission = ReceivablesPermissions.ReceivableRead,
            },
            new MenuItemDefinition("receivables.receipts", 20, "banknote")
            {
                Parent = Section, Route = "/receivables/receipts", Permission = ReceivablesPermissions.ReceiptRead,
            },
            new MenuItemDefinition("receivables.my_cash", 22, "coins")
            {
                Parent = Section, Route = "/receivables/cash", Permission = ReceivablesPermissions.CashSessionOperate,
            },
            new MenuItemDefinition("receivables.cash_sessions", 24, "clipboard-list")
            {
                Parent = Section, Route = "/receivables/cash-sessions", Permission = ReceivablesPermissions.CashSessionRead,
            },
            new MenuItemDefinition(WithholdingsMenuCondition.Item, 26, "receipt-text")
            {
                Parent = Section, Route = "/receivables/withholdings", Permission = ReceivablesPermissions.WithholdingRead,
            },
            new MenuItemDefinition("receivables.payable", 30, "file-clock")
            {
                Parent = Section, Route = "/receivables/payable", Permission = ReceivablesPermissions.PayableRead,
            },
            new MenuItemDefinition("receivables.disbursements", 40, "send")
            {
                Parent = Section, Route = "/receivables/disbursements", Permission = ReceivablesPermissions.DisbursementRead,
            },
            new MenuItemDefinition("receivables.accounting_export", 50, "file-spreadsheet")
            {
                Parent = Section, Route = "/receivables/accounting-export", Permission = ReceivablesPermissions.AccountingExport,
            },
            new MenuItemDefinition("receivables.cash_registers", 60, "calculator")
            {
                Parent = Section, Route = "/receivables/cash-registers", Permission = ReceivablesPermissions.CashRegisterManage,
            });
        services.AddMenuCondition<WithholdingsMenuCondition>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapReceivablesEndpoints().MapWithholdingEndpoints().MapCashEndpoints();

    private static PermissionDefinition Permission(string code, params string[] roles) =>
        new(code, "permissions." + code, ModuleName) { DefaultRoles = roles };
}

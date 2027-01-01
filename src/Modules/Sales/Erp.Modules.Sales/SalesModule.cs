using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents;
using Erp.Documents.Accounting;
using Erp.Documents.Calculation;
using Erp.Documents.Fiscal;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Documents;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Endpoints;
using Erp.Modules.Sales.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NumberedType = Erp.Modules.Organization.Contracts.DocumentTypeDefinition;

namespace Erp.Modules.Sales;

/// <summary>Cotizaciones, pedidos y facturas de venta sobre el motor de documentos (ADR-0022, ADR-0024).</summary>
public sealed class SalesModule : IModule
{
    public const string ModuleName = SalesDocumentTypes.Store;

    private const string Section = "sales.section";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SalesDbContext>(configuration);
        services.AddDocumentEngine<SalesDbContext>();
        services.AddDocumentType(Name, SalesDocumentTypes.Quote, type => type.RequireParty());
        services.AddDocumentType(Name, SalesDocumentTypes.Order, type => type
            .RequireParty()
            .AddState(DocumentTrack.Lifecycle, SalesStates.Cancelled, isVoided: true)
            .AddTransition(
                DocumentTrack.Lifecycle,
                new DocumentTransition(SalesStates.Cancel, [DocumentStates.Issued], SalesStates.Cancelled) { RequiresReason = true }));
        // Anular una factura o nota (con motivo) lo decide SalesVoidGuard: estado fiscal, pagos aplicados y notas que la corrigen.
        services.AddDocumentType(Name, SalesDocumentTypes.Invoice, type => type.RequireParty());
        services.AddDocumentType(Name, SalesDocumentTypes.PosTicket, type => type.RequireParty());
        services.AddDocumentType(Name, SalesDocumentTypes.CreditNote, type => type
            .RequireParty()
            .TaxRulesFromSource(DocumentLinkKinds.Return));
        services.AddDocumentType(Name, SalesDocumentTypes.DebitNote, type => type.RequireParty());
        services.AddDocumentType(Name, SalesDocumentTypes.Return, type => type
            .RequireParty()
            .TaxRulesFromSource(DocumentLinkKinds.Fulfill));
        services.AddDocumentTypes(
            Name,
            new NumberedType(SalesDocumentTypes.Quote),
            new NumberedType(SalesDocumentTypes.Order),
            new NumberedType(SalesDocumentTypes.Invoice),
            new NumberedType(SalesDocumentTypes.PosTicket),
            new NumberedType(SalesDocumentTypes.CreditNote),
            new NumberedType(SalesDocumentTypes.DebitNote),
            new NumberedType(SalesDocumentTypes.Return));

        services.AddScoped<SalesDetails>();
        services.AddScoped<ISalesStore>(sp => sp.GetRequiredService<SalesDetails>());
        services.AddScoped<ICorrectedDocumentSource>(sp => sp.GetRequiredService<SalesDetails>());
        services.AddScoped<IFiscalDocumentDetailSource, SalesFiscalDetails>();
        services.AddScoped<ISalesEngine, SalesEngine>();
        services.AddScoped<ISalesSummarySource, SalesSummarySource>();
        services.AddScoped<ReferenceRates>();
        services.AddScoped<SalesLineBuilder>();
        services.AddScoped<SalesApprovals>();
        services.AddScoped<SalesStockLines>();
        services.AddScoped<SalesDocuments>();
        services.AddScoped<SalesCorrections>();
        services.AddScoped<SalesQueries>();
        services.AddScoped<ProductLookup>();
        services.TryAddScoped<ICustomerCreditApi, PartiesCustomerCredit>();
        services.TryAddScoped<IInvoicePaymentsApi, NoInvoicePayments>();
        services.TryAddScoped<IReceivablesLedger, NoReceivablesLedger>();
        services.TryAddScoped<IDocumentReceiptsApi, NoDocumentReceipts>();
        services.AddScoped<SaleCollection>();
        services.AddScoped<CommissionStore>();
        services.AddScoped<ICommissionRateStore>(sp => sp.GetRequiredService<CommissionStore>());
        services.AddScoped<ICommissionLedger>(sp => sp.GetRequiredService<CommissionStore>());
        services.AddScoped<CommissionRates>();
        services.AddScoped<CommissionQueries>();
        services.AddScoped<ICommissionReport, CommissionReport>();
        services.RemoveAll<IAnnulmentPolicy>().AddScoped<IAnnulmentPolicy, ConfigurableAnnulmentPolicy>();

        services.AddScoped<IDocumentCalculationStep, ReferencePriceStep>();
        services.AddScoped<IDocumentCalculationStep, GlobalDiscountStep>();
        services.AddScoped<IDocumentCalculationStep, CreditResidualStep>();
        services.AddScoped<ITaxLineSplitter, KitTaxSplitter>();

        // En este orden: primero lo que solo revisa, después lo que escribe.
        services.AddScoped<IDocumentEffect, DiscountCheckEffect>();
        services.AddScoped<IDocumentEffect, CreditCheckEffect>();
        services.AddScoped<IDocumentEffect, InstallmentsEffect>();
        services.AddScoped<IDocumentEffect, OrderReservationEffect>();
        services.AddScoped<IDocumentEffect, InvoiceStockEffect>();
        services.AddScoped<IDocumentEffect, ReturnStockEffect>();
        services.AddScoped<IDocumentEffect, ReceivableItemEffect>();
        services.AddScoped<IDocumentEffect, CollectionEffect>();
        services.AddScoped<IDocumentEffect, CommissionEffect>();
        services.AddScoped<IDocumentEffect, SalesDayChangedEffect>();
        services.AddScoped<IDocumentTransitionEffect, ReleaseOrderReservationsEffect>();
        services.AddScoped<IDocumentTransitionEffect, ReverseInvoiceStockEffect>();
        services.AddScoped<IDocumentTransitionEffect, CancelReceivableItemEffect>();
        services.AddScoped<IDocumentTransitionEffect, CommissionReversalEffect>();
        services.AddScoped<IDocumentTransitionEffect, SalesDayRevertedEffect>();
        services.AddDocumentAccounting<SalesDbContext>(
            Name,
            new DocumentPostingProfile(SalesDocumentTypes.Invoice, PartyIsDebit: true, "sales", "revenue", "receivables.customer"),
            new DocumentPostingProfile(SalesDocumentTypes.PosTicket, PartyIsDebit: true, "sales", "revenue", "receivables.customer"),
            new DocumentPostingProfile(SalesDocumentTypes.DebitNote, PartyIsDebit: true, "sales", "revenue", "receivables.customer"),
            new DocumentPostingProfile(SalesDocumentTypes.CreditNote, PartyIsDebit: false, "sales", "returns", "receivables.customer"));
        services.AddScoped<IDocumentTransitionGuard, SalesVoidGuard>();

        services.AddParameters(Name, SalesParameters.All);
        services.AddApprovableResources(
            Name,
            new ApprovableResource(SalesAccess.ApprovableResource(Domain.ApprovalKind.Discount), "approvables.sales.discount"),
            new ApprovableResource(SalesAccess.ApprovableResource(Domain.ApprovalKind.Credit), "approvables.sales.credit"));
        services.AddPermissions(
            Name,
            Permission(SalesPermissions.QuoteRead, DefaultRoles.Seller, DefaultRoles.Accountant),
            Permission(SalesPermissions.QuoteCreate, DefaultRoles.Seller),
            Permission(SalesPermissions.OrderRead, DefaultRoles.Seller, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(SalesPermissions.OrderCreate, DefaultRoles.Seller),
            Permission(SalesPermissions.OrderCancel, DefaultRoles.Seller),
            Permission(SalesPermissions.InvoiceRead, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.Accountant),
            Permission(SalesPermissions.InvoiceCreate, DefaultRoles.Seller),
            Permission(SalesPermissions.InvoiceVoid, DefaultRoles.Accountant),
            Permission(SalesPermissions.PosTicketRead, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.Accountant),
            Permission(SalesPermissions.PosTicketCreate, DefaultRoles.Seller, DefaultRoles.Cashier),
            Permission(SalesPermissions.PosTicketVoid, DefaultRoles.Accountant),
            Permission(SalesPermissions.CreditNoteRead, DefaultRoles.Seller, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(SalesPermissions.CreditNoteCreate, DefaultRoles.Accountant),
            Permission(SalesPermissions.CreditNoteVoid, DefaultRoles.Accountant),
            Permission(SalesPermissions.DebitNoteRead, DefaultRoles.Seller, DefaultRoles.Accountant),
            Permission(SalesPermissions.DebitNoteCreate, DefaultRoles.Accountant),
            Permission(SalesPermissions.DebitNoteVoid, DefaultRoles.Accountant),
            Permission(SalesPermissions.ReturnRead, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(SalesPermissions.ReturnCreate, DefaultRoles.WarehouseKeeper),

            // El vendedor no ve ninguna comisión, tampoco la suya. Definirlas es solo del administrador.
            Permission(SalesPermissions.CommissionRead, DefaultRoles.Accountant),
            Permission(SalesPermissions.CommissionManage),

            // Especiales: ningún rol los trae; el administrador los asigna (con su límite) a quien deba tenerlos.
            Permission(SalesPermissions.PriceOverride),
            Permission(SalesPermissions.DiscountApprove),
            Permission(SalesPermissions.CreditApprove));
        services.AddMenuItems(
            Name,
            typeof(SalesModule).Assembly,
            new MenuItemDefinition(Section, 150, "receipt"),
            new MenuItemDefinition("sales.pos", 5, "shopping-basket")
            {
                Parent = Section, Route = "/sales/pos", Permission = SalesPermissions.PosTicketCreate,
            },
            new MenuItemDefinition("sales.quick_invoice", 10, "zap")
            {
                Parent = Section, Route = "/sales/quick-invoice", Permission = SalesPermissions.InvoiceCreate,
            },
            new MenuItemDefinition("sales.invoices", 20, "file-text")
            {
                Parent = Section, Route = "/sales/invoices", Permission = SalesPermissions.InvoiceRead,
            },
            new MenuItemDefinition("sales.pos_tickets", 21, "receipt")
            {
                Parent = Section, Route = "/sales/pos-tickets", Permission = SalesPermissions.PosTicketRead,
            },
            new MenuItemDefinition("sales.credit_notes", 22, "file-minus")
            {
                Parent = Section, Route = "/sales/credit-notes", Permission = SalesPermissions.CreditNoteRead,
            },
            new MenuItemDefinition("sales.debit_notes", 24, "file-plus")
            {
                Parent = Section, Route = "/sales/debit-notes", Permission = SalesPermissions.DebitNoteRead,
            },
            new MenuItemDefinition("sales.returns", 26, "package-open")
            {
                Parent = Section, Route = "/sales/returns", Permission = SalesPermissions.ReturnRead,
            },
            new MenuItemDefinition("sales.orders", 30, "clipboard-list")

            {
                Parent = Section, Route = "/sales/orders", Permission = SalesPermissions.OrderRead,
            },
            new MenuItemDefinition("sales.quotes", 40, "file")
            {
                Parent = Section, Route = "/sales/quotes", Permission = SalesPermissions.QuoteRead,
            },
            new MenuItemDefinition("sales.approvals", 50, "check-circle")
            {
                Parent = Section, Route = "/sales/approvals", Permission = SalesPermissions.DiscountApprove,
            },
            new MenuItemDefinition("sales.commissions", 60, "percent")
            {
                Parent = Section, Route = "/sales/commissions", Permission = SalesPermissions.CommissionRead,
            });
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapSalesEndpoints();

    private static PermissionDefinition Permission(string code, params string[] roles) =>
        new(code, "permissions." + code, ModuleName) { DefaultRoles = roles };
}

using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents;
using Erp.Documents.Accounting;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Endpoints;
using Erp.Modules.Purchasing.Infrastructure;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Rules.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NumberedType = Erp.Modules.Organization.Contracts.DocumentTypeDefinition;

namespace Erp.Modules.Purchasing;

/// <summary>
/// Solicitudes, órdenes, recepciones, facturas, documentos soporte, devoluciones y notas crédito de proveedor sobre el motor de documentos
/// (ADR-0022, ADR-0026).
/// </summary>
public sealed class PurchasingModule : IModule
{
    public const string ModuleName = PurchasingDocumentTypes.Store;

    private const string Section = "purchasing.section";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PurchasingDbContext>(configuration);
        services.AddDocumentEngine<PurchasingDbContext>();

        // La solicitud es interna: aún no hay proveedor.
        services.AddDocumentType(Name, PurchasingDocumentTypes.Requisition, _ => { });
        services.AddDocumentType(Name, PurchasingDocumentTypes.Order, type => type
            .RequireParty()
            .AddState(DocumentTrack.Lifecycle, PurchasingStates.Closed, isVoided: false)
            .AddState(DocumentTrack.Lifecycle, PurchasingStates.Cancelled, isVoided: true)
            .AddTransition(
                DocumentTrack.Lifecycle,
                new DocumentTransition(PurchasingStates.Close, [DocumentStates.Issued], PurchasingStates.Closed) { RequiresReason = true })
            .AddTransition(
                DocumentTrack.Lifecycle,
                new DocumentTransition(PurchasingStates.Cancel, [DocumentStates.Issued], PurchasingStates.Cancelled) { RequiresReason = true }));
        services.AddDocumentType(Name, PurchasingDocumentTypes.Receipt, type => type
            .RequireParty()
            .TaxRulesFromSource(DocumentLinkKinds.Fulfill));
        services.AddDocumentType(Name, PurchasingDocumentTypes.Invoice, type => type.RequireParty());
        services.AddDocumentType(Name, PurchasingDocumentTypes.SupportDocument, type => type.RequireParty());
        services.AddDocumentType(Name, PurchasingDocumentTypes.Return, type => type
            .RequireParty()
            .TaxRulesFromSource(DocumentLinkKinds.Return));
        services.AddDocumentType(Name, PurchasingDocumentTypes.CreditNote, type => type
            .RequireParty()
            .TaxRulesFromSource(DocumentLinkKinds.Return));
        services.AddDocumentType(Name, PurchasingDocumentTypes.WithholdingCertificate, type => type.RequireParty().WithFixedAmounts());
        services.AddDocumentTypes(
            Name,
            [
                .. PurchasingDocumentTypes.All.Select(code => new NumberedType(code)),
                new NumberedType(PurchasingDocumentTypes.WithholdingCertificate) { OnlyWithCertificates = true },
            ]);

        services.AddScoped<PurchasingStore>();
        services.AddScoped<IPurchasingStore>(sp => sp.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchasingEngine, PurchasingEngine>();
        services.AddScoped<PurchaseLineBuilder>();
        services.AddScoped<OrderApprovals>();
        services.AddScoped<PurchasingDocuments>();
        services.AddScoped<PurchaseFlows>();
        services.AddScoped<PurchasingQueries>();
        services.AddScoped<IOpenOrdersReport, OpenOrdersReport>();
        services.AddScoped<ICertificateStore, CertificateStore>();
        services.AddScoped<CertificateIssuer>();
        services.AddScoped<CertificateQueries>();
        services.AddScoped<IDocumentPrintDataSource, CertificatePrintData>();
        services.AddScoped<IFiscalDocumentDetailSource, PurchasingFiscalDetails>();
        services.AddScoped<IFiscalCertificateSource, IssuedCertificateSource>();

        // En este orden: primero lo que solo revisa, después lo que escribe.
        services.AddScoped<IDocumentEffect, OrderApprovalEffect>();
        services.AddScoped<IDocumentEffect, InvoiceMatchEffect>();
        services.AddScoped<IDocumentEffect, ReceiptStockEffect>();
        services.AddScoped<IDocumentEffect, PurchaseReturnStockEffect>();
        services.AddScoped<IDocumentEffect, PayableItemEffect>();
        services.AddScoped<IDocumentEffect, CertificateSourcesEffect>();
        services.AddScoped<IDocumentTransitionEffect, CertifiedSourceEffect>();
        services.AddScoped<IDocumentTransitionEffect, CancelPayableItemEffect>();
        services.TryAddScoped<IReceivablesLedger, NoPayablesLedger>();
        services.AddDocumentAccounting<PurchasingDbContext>(
            Name,
            new DocumentPostingProfile(PurchasingDocumentTypes.Invoice, PartyIsDebit: false, "purchasing", "expense", "payables.supplier"),
            new DocumentPostingProfile(PurchasingDocumentTypes.SupportDocument, PartyIsDebit: false, "purchasing", "expense", "payables.supplier"),
            new DocumentPostingProfile(PurchasingDocumentTypes.CreditNote, PartyIsDebit: true, "purchasing", "returns", "payables.supplier"));

        services.AddParameters(Name, PurchasingParameters.All);
        services.AddRuleDefinitions(Name, OrderApprovalRules.Definition);
        services.AddApprovableResources(Name, new ApprovableResource(PurchasingAccess.ApprovableOrder, "approvables.purchasing.order"));
        services.AddPermissions(
            Name,
            Permission(PurchasingPermissions.RequisitionRead, DefaultRoles.Purchasing, DefaultRoles.WarehouseKeeper),
            Permission(PurchasingPermissions.RequisitionCreate, DefaultRoles.Purchasing, DefaultRoles.WarehouseKeeper),
            Permission(PurchasingPermissions.OrderRead, DefaultRoles.Purchasing, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.OrderCreate, DefaultRoles.Purchasing),
            Permission(PurchasingPermissions.OrderClose, DefaultRoles.Purchasing),
            Permission(PurchasingPermissions.ReceiptRead, DefaultRoles.Purchasing, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.ReceiptCreate, DefaultRoles.WarehouseKeeper),
            Permission(PurchasingPermissions.InvoiceRead, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.InvoiceCreate, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.SupportDocumentRead, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.SupportDocumentCreate, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.ReturnRead, DefaultRoles.Purchasing, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.ReturnCreate, DefaultRoles.WarehouseKeeper),
            Permission(PurchasingPermissions.CreditNoteRead, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.CreditNoteCreate, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.CertificateRead, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.CertificateCreate, DefaultRoles.Accountant),
            Permission(PurchasingPermissions.CertificateVoid, DefaultRoles.Accountant),

            // Especial: ningún rol lo trae; el administrador lo asigna (con su límite de monto) a quien deba aprobar.
            Permission(PurchasingPermissions.OrderApprove));
        services.AddMenuItems(
            Name,
            typeof(PurchasingModule).Assembly,
            new MenuItemDefinition(Section, 160, "shopping-cart"),
            new MenuItemDefinition("purchasing.pending_receipts", 10, "truck")
            {
                Parent = Section, Route = "/purchasing/pending-receipts", Permission = PurchasingPermissions.ReceiptCreate,
            },
            new MenuItemDefinition("purchasing.quick_receipt", 12, "scan-line")
            {
                Parent = Section, Route = "/purchasing/quick-receipt", Permission = PurchasingPermissions.ReceiptCreate,
            },
            new MenuItemDefinition("purchasing.orders", 20, "clipboard-list")
            {
                Parent = Section, Route = "/purchasing/orders", Permission = PurchasingPermissions.OrderRead,
            },
            new MenuItemDefinition("purchasing.invoices", 30, "file-text")
            {
                Parent = Section, Route = "/purchasing/invoices", Permission = PurchasingPermissions.InvoiceRead,
            },
            new MenuItemDefinition(CertificatesMenuCondition.Item, 35, "receipt-text")
            {
                Parent = Section, Route = "/purchasing/withholding-certificates", Permission = PurchasingPermissions.CertificateRead,
            },
            new MenuItemDefinition("purchasing.approvals", 40, "check-circle")
            {
                Parent = Section, Route = "/purchasing/approvals", Permission = PurchasingPermissions.OrderApprove,
            });
        services.AddMenuCondition<CertificatesMenuCondition>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPurchasingEndpoints();

    private static PermissionDefinition Permission(string code, params string[] roles) =>
        new(code, "permissions." + code, ModuleName) { DefaultRoles = roles };
}

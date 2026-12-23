using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Permiso de cada acción según el tipo de documento.</summary>
internal static class SalesAccess
{
    public static string ReadPermission(string type) => type switch
    {
        SalesDocumentTypes.Quote => SalesPermissions.QuoteRead,
        SalesDocumentTypes.Order => SalesPermissions.OrderRead,
        SalesDocumentTypes.PosTicket => SalesPermissions.PosTicketRead,
        SalesDocumentTypes.CreditNote => SalesPermissions.CreditNoteRead,
        SalesDocumentTypes.DebitNote => SalesPermissions.DebitNoteRead,
        SalesDocumentTypes.Return => SalesPermissions.ReturnRead,
        _ => SalesPermissions.InvoiceRead,
    };

    public static string CreatePermission(string type) => type switch
    {
        SalesDocumentTypes.Quote => SalesPermissions.QuoteCreate,
        SalesDocumentTypes.Order => SalesPermissions.OrderCreate,
        SalesDocumentTypes.PosTicket => SalesPermissions.PosTicketCreate,
        SalesDocumentTypes.CreditNote => SalesPermissions.CreditNoteCreate,
        SalesDocumentTypes.DebitNote => SalesPermissions.DebitNoteCreate,
        SalesDocumentTypes.Return => SalesPermissions.ReturnCreate,
        _ => SalesPermissions.InvoiceCreate,
    };

    public static string VoidPermission(string type) => type switch
    {
        SalesDocumentTypes.PosTicket => SalesPermissions.PosTicketVoid,
        SalesDocumentTypes.CreditNote => SalesPermissions.CreditNoteVoid,
        SalesDocumentTypes.DebitNote => SalesPermissions.DebitNoteVoid,
        _ => SalesPermissions.InvoiceVoid,
    };

    public static string ApprovePermission(ApprovalKind kind) =>
        kind == ApprovalKind.Discount ? SalesPermissions.DiscountApprove : SalesPermissions.CreditApprove;

    /// <summary>Recurso aprobable (segregación de funciones) de cada clase de aprobación.</summary>
    public static string ApprovableResource(ApprovalKind kind) => kind == ApprovalKind.Discount ? "sales.discount" : "sales.credit";

    public static DataScopeRef Branch(Guid branchId) => new(DataScopeKind.Branch, branchId);
}

/// <summary>Lo que supera el cupo de crédito.</summary>
/// <param name="Amount">Lo que se cobra del documento, en la moneda del límite.</param>
internal sealed record CreditShortfall(CustomerCredit Credit, decimal Amount);

/// <summary>Qué necesita aprobación en un borrador y el ciclo de las solicitudes.</summary>
internal sealed class SalesApprovals(
    ISalesStore details,
    ICustomerCreditApi credit,
    ICurrencyConverter converter,
    IBranchCalendar calendar,
    IAccessControl access,
    ISegregationOfDuties segregation,
    ICurrentUser user,
    TimeProvider clock)
{
    /// <summary>El mayor descuento efectivo del documento (línea y global), en porcentaje.</summary>
    public async Task<decimal> RequiredDiscountAsync(Document document, CancellationToken cancellationToken)
    {
        var parts = await details.GetAsync(document.Id, cancellationToken);
        return Discounts.MaxEffectivePercent(document, parts.GlobalDiscountPercent);
    }

    /// <summary>
    /// Si el documento, vendido a crédito, supera el cupo del cliente: con qué importe. <c>null</c> si es de contado, el cliente
    /// no tiene límite o cabe. Usa el total ya calculado del documento.
    /// </summary>
    public async Task<Result<CreditShortfall?>> RequiredCreditAsync(Document document, CancellationToken cancellationToken)
    {
        var terms = (await details.GetAsync(document.Id, cancellationToken)).Terms;
        if (terms is null || !terms.Payment.UsesCredit || document.PartyId is not { } customer ||
            await credit.GetAsync(customer, cancellationToken) is not { } limit)
        {
            return Result.Success<CreditShortfall?>(null);
        }

        var amount = document.PayableTotal;
        if (limit.Currency != document.CurrencyCode)
        {
            var now = await calendar.NowAsync(document.BranchId, cancellationToken);
            var converted = await converter.ConvertAsync(
                new ConversionRequest(amount, document.CurrencyCode, limit.Currency, document.DocumentDate ?? now!.Date, now!.Time, RateTypes.Official),
                cancellationToken);
            if (converted.IsFailure)
            {
                return Result.Failure<CreditShortfall?>(converted.Error);
            }

            amount = converted.Value.Amount.Amount;
        }

        return Result.Success(limit.Allows(amount) ? null : new CreditShortfall(limit, amount));
    }

    /// <summary>Pide aprobar lo que hoy el borrador necesita de esa clase (el valor lo calcula el servidor, no el cliente).</summary>
    public async Task<Result<SalesApproval>> RequestAsync(Document document, ApprovalKind kind, string? note, CancellationToken cancellationToken)
    {
        if (!document.IsEditable)
        {
            return Result.Failure<SalesApproval>(DocumentErrors.NotEditable.With("status", document.Status));
        }

        decimal value;
        string? currency = null;
        if (kind == ApprovalKind.Discount)
        {
            value = await RequiredDiscountAsync(document, cancellationToken);
            var allowed = value > 0 && (await access.AuthorizeValueAsync(
                SalesAccess.CreatePermission(document.DocumentType), SalesAccess.Branch(document.BranchId),
                StandardLimits.MaxDiscountPercent, new LimitValue(value), cancellationToken)).IsSuccess;
            if (value == 0 || allowed)
            {
                return Result.Failure<SalesApproval>(SalesErrors.ApprovalNotNeeded);
            }
        }
        else
        {
            var needed = await RequiredCreditAsync(document, cancellationToken);
            if (needed.IsFailure)
            {
                return Result.Failure<SalesApproval>(needed.Error);
            }

            if (needed.Value is not { } shortfall || document.DocumentType == SalesDocumentTypes.Quote)
            {
                return Result.Failure<SalesApproval>(SalesErrors.ApprovalNotNeeded);
            }

            (value, currency) = (shortfall.Amount, shortfall.Credit.Currency);
        }

        var approval = SalesApproval.Request(document.Id, kind, value, currency, note, user.UserId, clock.GetUtcNow());
        if (approval.IsSuccess)
        {
            details.Add(approval.Value);
        }

        return approval;
    }

    /// <summary>
    /// Aprueba o rechaza. Exige el permiso de aprobar en la sucursal del documento, que quien aprueba no sea quien pidió y, al
    /// aprobar, que el valor quepa en su propio límite (descuento máximo o importe máximo de aprobación).
    /// </summary>
    public async Task<Result> DecideAsync(
        SalesApproval approval, Document document, bool approve, string? note, CancellationToken cancellationToken)
    {
        var permission = SalesAccess.ApprovePermission(approval.Kind);
        var scope = SalesAccess.Branch(document.BranchId);
        var allowed = !approve
            ? await access.AuthorizeAsync(permission, scope, cancellationToken)
            : approval.Kind == ApprovalKind.Discount
                ? await access.AuthorizeValueAsync(permission, scope, StandardLimits.MaxDiscountPercent, new LimitValue(approval.RequestedValue), cancellationToken)
                : await access.AuthorizeValueAsync(
                    permission, scope, StandardLimits.MaxApprovalAmount, new LimitValue(approval.RequestedValue, approval.Currency), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var segregated = await segregation.CheckApprovalAsync(SalesAccess.ApprovableResource(approval.Kind), approval.RequestedBy, cancellationToken);
        if (segregated.IsFailure)
        {
            return segregated;
        }

        if (!document.IsEditable)
        {
            return Result.Failure(DocumentErrors.NotEditable.With("status", document.Status));
        }

        return approve ? approval.Approve(user.UserId, clock.GetUtcNow()) : approval.Reject(user.UserId, clock.GetUtcNow(), note);
    }
}

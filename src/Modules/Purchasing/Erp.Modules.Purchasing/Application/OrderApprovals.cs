using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.Modules.Rules.Contracts;
using Erp.Rules;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Application;

/// <summary>
/// Tipo de reglas con el que cada tenant decide qué órdenes de compra necesitan aprobación (ADR-0014): por monto, categoría de
/// los productos, sucursal o moneda. Sin un conjunto publicado ninguna la necesita.
/// </summary>
internal static class OrderApprovalRules
{
    /// <summary>Código del conjunto que se consulta.</summary>
    public const string RuleSetCode = "purchase_order_approval";

    /// <summary>Total de la orden (con impuestos) en la moneda de la empresa.</summary>
    public const string OrderTotal = "order.total";

    public const string OrderCurrency = "order.currency";

    public const string BranchCode = "branch.code";

    /// <summary>Categoría de los productos (su id); ausente en los que no tienen.</summary>
    public const string Category = "line.category";

    /// <summary>Neto de las líneas de esa categoría en la moneda de la empresa.</summary>
    public const string CategoryTotal = "line.category_total";

    public const string ApprovalRequired = "approval_required";

    public static readonly RuleDefinition Definition = new(
        "purchasing.order_approval",
        [
            new RuleField(OrderTotal, RuleValueKind.Number),
            new RuleField(OrderCurrency, RuleValueKind.Text),
            new RuleField(BranchCode, RuleValueKind.Text),
            new RuleField(Category, RuleValueKind.Text),
            new RuleField(CategoryTotal, RuleValueKind.Number),
        ],
        [new RuleField(ApprovalRequired, RuleValueKind.Boolean) { Required = true }]);
}

/// <summary>Importes de una orden en la moneda de la empresa.</summary>
/// <param name="Rate">Unidades de la moneda de la empresa por una del documento.</param>
internal sealed record BaseAmounts(decimal Rate, decimal Total, string Currency);

/// <summary>Qué piden las reglas para una orden y el ciclo de sus aprobaciones.</summary>
internal sealed class OrderApprovals(
    IPurchasingStore store,
    IRuleEvaluator rules,
    ICatalogProductsApi catalog,
    IOrganizationDirectory organization,
    IDocumentCurrencies currencies,
    IBranchCalendar calendar,
    DocumentTypeRegistry types,
    IAccessControl access,
    ISegregationOfDuties segregation,
    ICurrentUser user,
    TimeProvider clock)
{
    /// <summary>
    /// Total en la moneda de la empresa: con la tasa fijada (al emitir) o, en un borrador en otra moneda, con la vigente.
    /// </summary>
    public async Task<Result<BaseAmounts>> BaseAmountsAsync(Document document, CancellationToken cancellationToken)
    {
        var rate = 1m;
        if (document.IsRateFixed)
        {
            rate = document.ExchangeRate;
        }
        else if (document.CurrencyCode != document.BaseCurrencyCode)
        {
            var now = await calendar.NowAsync(document.BranchId, cancellationToken);
            if (now is null)
            {
                return Result.Failure<BaseAmounts>(DocumentErrors.BranchNotFound);
            }

            var type = types.Find(document.DocumentType);
            var found = type.IsFailure
                ? Result.Failure<FixedRate>(type.Error)
                : await currencies.GetRateAsync(
                    document.CurrencyCode, document.BaseCurrencyCode, document.DocumentDate ?? now.Date, now.Time, type.Value.RateType, cancellationToken);
            if (found.IsFailure)
            {
                return Result.Failure<BaseAmounts>(found.Error);
            }

            rate = found.Value.Rate;
        }

        var total = document.IsRateFixed ? document.BaseTotal : decimal.Round(document.Total * rate, 4, MidpointRounding.AwayFromZero);
        return Result.Success(new BaseAmounts(rate, total, document.BaseCurrencyCode));
    }

    /// <summary>
    /// Evalúa el conjunto <see cref="OrderApprovalRules.RuleSetCode"/> una vez por categoría de producto de la orden (las reglas
    /// no admiten atributos con varios valores): basta que una regla aplicada lo pida.
    /// </summary>
    public async Task<Result<ApprovalNeed>> NeedAsync(Document document, BaseAmounts amounts, CancellationToken cancellationToken)
    {
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var products = await catalog.FindManyAsync([.. items.Select(l => l.VariantId ?? l.ProductId).OfType<Guid>()], cancellationToken);
        var branch = await organization.FindBranchAsync(document.BranchId, cancellationToken);
        var byCategory = items
            .GroupBy(l => products.GetValueOrDefault(l.VariantId ?? l.ProductId ?? Guid.Empty)?.CategoryId)
            .Select(g => (Category: g.Key, Net: decimal.Round(g.Sum(l => l.NetAmount) * amounts.Rate, 4, MidpointRounding.AwayFromZero)))
            .DefaultIfEmpty((Category: (Guid?)null, Net: 0m))
            .ToList();
        var date = document.DocumentDate ?? (await calendar.NowAsync(document.BranchId, cancellationToken))?.Date ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        Guid? ruleSetId = null;
        var applied = new List<string>();
        foreach (var (category, net) in byCategory)
        {
            var values = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
            {
                [OrderApprovalRules.OrderTotal] = RuleValue.From(amounts.Total),
                [OrderApprovalRules.OrderCurrency] = RuleValue.From(document.CurrencyCode),
                [OrderApprovalRules.CategoryTotal] = RuleValue.From(net),
            };
            if (branch is not null)
            {
                values[OrderApprovalRules.BranchCode] = RuleValue.From(branch.Code);
            }

            if (category is { } id)
            {
                values[OrderApprovalRules.Category] = RuleValue.From(id.ToString());
            }

            var context = RuleContext.Create(OrderApprovalRules.Definition, values);
            if (context.IsFailure)
            {
                return Result.Failure<ApprovalNeed>(context.Error);
            }

            var evaluated = await rules.EvaluateAsync(OrderApprovalRules.RuleSetCode, context.Value, date, cancellationToken);
            if (evaluated.IsFailure)
            {
                return evaluated.Error.Code == RuleEvaluationErrors.NotPublished.Code
                    ? Result.Success(ApprovalNeed.None)
                    : Result.Failure<ApprovalNeed>(evaluated.Error);
            }

            ruleSetId = evaluated.Value.RuleSetId;
            applied.AddRange(evaluated.Value.Applied
                .Where(r => r.Outcome.TryGetValue(OrderApprovalRules.ApprovalRequired, out var required) && required.Boolean)
                .Select(r => r.Code));
        }

        var codes = applied.Distinct(StringComparer.Ordinal).ToList();
        return Result.Success(new ApprovalNeed(codes.Count > 0, ruleSetId, codes));
    }

    /// <summary>Pide aprobar la orden por su total de ahora (lo calcula el servidor, no el cliente).</summary>
    public async Task<Result<PurchaseApproval>> RequestAsync(Document document, string? note, CancellationToken cancellationToken)
    {
        if (!document.IsEditable)
        {
            return Result.Failure<PurchaseApproval>(DocumentErrors.NotEditable.With("status", document.Status));
        }

        var amounts = await BaseAmountsAsync(document, cancellationToken);
        if (amounts.IsFailure)
        {
            return Result.Failure<PurchaseApproval>(amounts.Error);
        }

        var need = await NeedAsync(document, amounts.Value, cancellationToken);
        if (need.IsFailure)
        {
            return Result.Failure<PurchaseApproval>(need.Error);
        }

        if (!need.Value.Required)
        {
            return Result.Failure<PurchaseApproval>(PurchasingErrors.ApprovalNotNeeded);
        }

        var approval = PurchaseApproval.Request(
            document.Id, amounts.Value.Total, amounts.Value.Currency, need.Value, note, user.UserId, clock.GetUtcNow());
        if (approval.IsSuccess)
        {
            store.Add(approval.Value);
        }

        return approval;
    }

    /// <summary>
    /// Aprueba o rechaza. Exige el permiso de aprobar en la sucursal de la orden y, al aprobar, que el importe quepa en el monto
    /// máximo de aprobación propio. Ni quien pidió la aprobación ni quien creó la orden pueden decidirla (ADR-0011).
    /// </summary>
    public async Task<Result> DecideAsync(
        PurchaseApproval approval, Document document, bool approve, string? note, CancellationToken cancellationToken)
    {
        var scope = PurchasingAccess.Branch(document.BranchId);
        var allowed = approve
            ? await access.AuthorizeValueAsync(
                PurchasingPermissions.OrderApprove, scope, StandardLimits.MaxApprovalAmount,
                new LimitValue(approval.RequestedAmount, approval.Currency), cancellationToken)
            : await access.AuthorizeAsync(PurchasingPermissions.OrderApprove, scope, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var segregated = await segregation.CheckApprovalAsync(PurchasingAccess.ApprovableOrder, approval.RequestedBy, cancellationToken);
        if (segregated.IsSuccess && await store.CreatedByAsync(document.Id, cancellationToken) is { } creator && creator != approval.RequestedBy)
        {
            segregated = await segregation.CheckApprovalAsync(PurchasingAccess.ApprovableOrder, creator, cancellationToken);
        }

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

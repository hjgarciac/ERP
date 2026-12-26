using System.Text.Json.Serialization;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Receivables.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Receivables.Endpoints;

public sealed record CreateCashRegisterRequest(Guid BranchId, string Code, string Name, bool IsActive);

/// <param name="RowVersion">La que vio quien edita.</param>
public sealed record UpdateCashRegisterRequest(string Code, string Name, bool IsActive, uint? RowVersion);

/// <param name="InUse">Tiene un turno abierto.</param>
public sealed record CashRegisterResponse(
    Guid Id, Guid CompanyId, Guid BranchId, string Code, string Name, bool IsActive, bool InUse, uint RowVersion)
{
    internal static CashRegisterResponse From(CashRegisterView view) => new(
        view.Register.Id, view.Register.CompanyId, view.Register.BranchId, view.Register.Code, view.Register.Name, view.Register.IsActive,
        view.InUse, view.RowVersion);
}

/// <param name="Currency"><c>null</c> = la moneda de la empresa.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record CashAmountRequest(string? Currency, decimal Amount);

/// <summary>Abre el turno de quien llama.</summary>
/// <param name="Opening">Base de efectivo, una vez por moneda; vacía si la caja abre sin dinero.</param>
public sealed record OpenCashSessionRequest(Guid RegisterId, IReadOnlyList<CashAmountRequest>? Opening);

/// <summary>Efectivo que entra o sale sin ser un cobro.</summary>
/// <param name="Kind"><c>in</c> o <c>out</c>.</param>
/// <param name="Concept">Entrada: <c>replenishment</c>, <c>other</c>. Salida: <c>bank_deposit</c>, <c>expense</c>, <c>other</c>.</param>
/// <param name="Currency"><c>null</c> = la moneda de la empresa.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record CashMovementRequest(string Kind, string Concept, string? Currency, decimal Amount, string Note);

/// <summary>Cierra el turno propio con lo que se contó.</summary>
/// <param name="Counts">Una vez por moneda, también las que quedaron en cero.</param>
public sealed record CloseCashSessionRequest(IReadOnlyList<CashAmountRequest> Counts, string? Note);

/// <param name="Note">Qué se concluyó de la diferencia.</param>
public sealed record ReviewCashSessionRequest(string Note);

/// <param name="Kind"><c>opening</c>, <c>in</c> o <c>out</c>.</param>
/// <param name="Amount">Siempre positivo: el sentido lo da <paramref name="Kind"/>.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record CashMovementResponse(Guid Id, string Kind, string Concept, string Currency, decimal Amount, string? Note)
{
    internal static CashMovementResponse From(CashMovement m) =>
        new(m.Id, ReceivablesNames.Write(m.Kind), m.Concept, m.Currency, m.Amount, m.Note);
}

/// <param name="CashierName"><c>null</c> si el usuario ya no está en la organización.</param>
/// <param name="Status">
/// <c>open</c>, <c>closed</c> (cuadró o la diferencia cabe en la tolerancia), <c>pending_review</c> o <c>reviewed</c>.
/// </param>
public sealed record CashSessionSummaryResponse(
    Guid Id, Guid RegisterId, string RegisterCode, string RegisterName, Guid CompanyId, Guid BranchId, Guid CashierId, string? CashierName,
    DateOnly OpenedOn, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, string Status)
{
    internal static CashSessionSummaryResponse From(CashSessionView view, string? cashierName)
    {
        var (session, register) = (view.Session, view.Register);
        return new CashSessionSummaryResponse(
            session.Id, register.Id, register.Code, register.Name, session.CompanyId, session.BranchId, session.CashierId, cashierName,
            session.OpenedOn, session.OpenedAt, session.ClosedAt, ReceivablesNames.Write(session.Status));
    }
}

/// <summary>Conteo de una moneda al cerrar.</summary>
/// <param name="Expected">Base + cobros en efectivo con sus impuestos + entradas − salidas.</param>
/// <param name="Difference">Contado − esperado: positivo es sobrante; negativo, faltante.</param>
/// <param name="DifferenceBase">En la moneda de la empresa, con la tasa del día del cierre.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record CashCountResponse(string Currency, decimal Expected, decimal Counted, decimal Difference, decimal DifferenceBase);

/// <summary>Cobrado en el turno por medio de pago; solo el efectivo entra en el arqueo.</summary>
[JsonNumberHandling(Json.Decimal)]
public sealed record CashCollectedResponse(string Method, string Currency, decimal Amount, int Receipts);

/// <summary>
/// Un turno con el efectivo que entró o salió sin ser un cobro. Mientras está abierto no trae ni lo cobrado ni lo esperado: el conteo es
/// a ciegas, también para quien lo mira desde fuera.
/// </summary>
/// <param name="Counts">Vacío hasta que se cierra.</param>
/// <param name="Collected">Vacío hasta que se cierra.</param>
public sealed record CashSessionResponse(
    CashSessionSummaryResponse Session,
    IReadOnlyList<CashMovementResponse> Movements,
    IReadOnlyList<CashCountResponse> Counts,
    IReadOnlyList<CashCollectedResponse> Collected,
    string? ClosingNote,
    Guid? ReviewedBy,
    string? ReviewerName,
    DateTimeOffset? ReviewedAt,
    string? ReviewNote)
{
    internal static CashSessionResponse From(CashSessionView view, IReadOnlyDictionary<Guid, string> names) => new(
        CashSessionSummaryResponse.From(view, names.GetValueOrDefault(view.Session.CashierId)),
        [.. view.Movements.Select(CashMovementResponse.From)],
        [.. view.Counts.Select(c => new CashCountResponse(c.Currency, c.Expected, c.Counted, c.Difference, c.DifferenceBase))],
        [.. view.Collected.Select(c => new CashCollectedResponse(c.Method, c.Currency, c.Amount, c.Receipts))],
        view.Session.ClosingNote,
        view.Session.ReviewedBy,
        view.Session.ReviewedBy is { } reviewer ? names.GetValueOrDefault(reviewer) : null,
        view.Session.ReviewedAt,
        view.Session.ReviewNote);
}

internal sealed class CreateCashRegisterRequestValidator : AbstractValidator<CreateCashRegisterRequest>
{
    public CreateCashRegisterRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.Code).NotEmpty().MaximumLength(CashRegister.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(CashRegister.NameMaxLength);
    }
}

internal sealed class UpdateCashRegisterRequestValidator : AbstractValidator<UpdateCashRegisterRequest>
{
    public UpdateCashRegisterRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(CashRegister.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(CashRegister.NameMaxLength);
        RuleFor(r => r.RowVersion).NotNull();
    }
}

internal sealed class CashAmountRequestValidator : AbstractValidator<CashAmountRequest>
{
    public CashAmountRequestValidator()
    {
        RuleFor(a => a.Currency).Length(3).When(a => a.Currency is not null);
        RuleFor(a => a.Amount).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
    }
}

internal sealed class OpenCashSessionRequestValidator : AbstractValidator<OpenCashSessionRequest>
{
    public OpenCashSessionRequestValidator()
    {
        RuleFor(r => r.RegisterId).NotEmpty();
        RuleFor(r => r.Opening).Must(o => o is null || o.Count <= CashDesk.MaxCurrencies);
        RuleForEach(r => r.Opening).SetValidator(new CashAmountRequestValidator());
    }
}

internal sealed class CloseCashSessionRequestValidator : AbstractValidator<CloseCashSessionRequest>
{
    public CloseCashSessionRequestValidator()
    {
        RuleFor(r => r.Counts).NotNull().Must(c => c is null || c.Count <= CashDesk.MaxCurrencies);
        RuleForEach(r => r.Counts).ChildRules(c =>
        {
            c.RuleFor(a => a.Currency).Length(3).When(a => a.Currency is not null);
            c.RuleFor(a => a.Amount).GreaterThanOrEqualTo(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
        });
        RuleFor(r => r.Note).MaximumLength(CashSession.NoteMaxLength);
    }
}

internal sealed class ReviewCashSessionRequestValidator : AbstractValidator<ReviewCashSessionRequest>
{
    public ReviewCashSessionRequestValidator() => RuleFor(r => r.Note).NotEmpty().MaximumLength(CashSession.NoteMaxLength);
}

internal sealed class CashMovementRequestValidator : AbstractValidator<CashMovementRequest>
{
    public CashMovementRequestValidator()
    {
        RuleFor(r => r.Kind).Must(k => ReceivablesNames.ReadCashKind(k) is not null);
        RuleFor(r => r.Concept).NotEmpty().MaximumLength(CashMovement.ConceptMaxLength);
        RuleFor(r => r.Currency).Length(3).When(r => r.Currency is not null);
        RuleFor(r => r.Amount).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
        RuleFor(r => r.Note).NotEmpty().MaximumLength(CashMovement.NoteMaxLength);
    }
}

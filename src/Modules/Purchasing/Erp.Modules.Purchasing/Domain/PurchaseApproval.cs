using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Domain;

public enum PurchaseApprovalStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// Solicitud de aprobación de una orden de compra en borrador. Aprueba un IMPORTE en la moneda de la empresa: el borrador se
/// puede seguir editando y la aprobación sirve mientras el total no lo supere. Quien la pide y quien creó la orden no la
/// aprueban (segregación de funciones, ADR-0011).
/// </summary>
public sealed class PurchaseApproval : TenantOwnedEntity<Guid>
{
    public const int NoteMaxLength = 500;
    public const int RulesMaxLength = 300;

    private PurchaseApproval(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    /// <summary>Total de la orden en la moneda de la empresa cuando se pidió.</summary>
    public decimal RequestedAmount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Versión del conjunto de reglas que pidió la aprobación.</summary>
    public Guid? RuleSetId { get; private set; }

    /// <summary>Códigos de las reglas que la pidieron, separados por coma: lo que ve quien aprueba.</summary>
    public string Rules { get; private set; } = string.Empty;

    public PurchaseApprovalStatus Status { get; private set; }

    public Guid RequestedBy { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public Guid? DecidedBy { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? Note { get; private set; }

    public static Result<PurchaseApproval> Request(
        Guid documentId, decimal amount, string currency, ApprovalNeed need, string? note, Guid userId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(need);
        if (note is { Length: > NoteMaxLength })
        {
            return Result.Failure<PurchaseApproval>(PurchasingErrors.NoteTooLong);
        }

        var rules = string.Join(",", need.Rules);
        return Result.Success(new PurchaseApproval(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            RequestedAmount = amount,
            Currency = currency,
            RuleSetId = need.RuleSetId,
            Rules = rules.Length <= RulesMaxLength ? rules : rules[..RulesMaxLength],
            Status = PurchaseApprovalStatus.Pending,
            RequestedBy = userId,
            RequestedAt = now,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        });
    }

    public Result Approve(Guid userId, DateTimeOffset now) => Decide(PurchaseApprovalStatus.Approved, userId, now, null);

    public Result Reject(Guid userId, DateTimeOffset now, string? note) => Decide(PurchaseApprovalStatus.Rejected, userId, now, note);

    /// <summary>Si esta aprobación permite emitir una orden por ese total.</summary>
    public bool Covers(decimal amount, string currency) =>
        Status == PurchaseApprovalStatus.Approved && amount <= RequestedAmount && string.Equals(Currency, currency, StringComparison.Ordinal);

    private Result Decide(PurchaseApprovalStatus status, Guid userId, DateTimeOffset now, string? note)
    {
        if (Status != PurchaseApprovalStatus.Pending)
        {
            return Result.Failure(PurchasingErrors.ApprovalNotPending);
        }

        if (note is { Length: > NoteMaxLength })
        {
            return Result.Failure(PurchasingErrors.NoteTooLong);
        }

        (Status, DecidedBy, DecidedAt) = (status, userId, now);
        if (!string.IsNullOrWhiteSpace(note))
        {
            Note = note.Trim();
        }

        return Result.Success();
    }
}

/// <summary>Lo que dicen las reglas de una orden.</summary>
/// <param name="Required">Si alguna regla aplicada pide aprobación.</param>
/// <param name="RuleSetId">Versión evaluada; <c>null</c> si no hay reglas publicadas.</param>
/// <param name="Rules">Códigos de las reglas que la piden.</param>
public sealed record ApprovalNeed(bool Required, Guid? RuleSetId, IReadOnlyList<string> Rules)
{
    public static ApprovalNeed None { get; } = new(false, null, []);
}

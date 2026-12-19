using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Domain;

public enum ApprovalKind
{
    /// <summary>Descuento por encima del límite del rol de quien emite (valor: porcentaje efectivo).</summary>
    Discount = 1,

    /// <summary>Importe por encima del crédito disponible del cliente (valor: importe en la moneda del límite).</summary>
    Credit = 2,
}

public enum ApprovalStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// Solicitud de aprobación de un borrador de venta. Aprueba un VALOR: el borrador se puede seguir editando y la aprobación
/// sirve mientras lo que pida no supere lo aprobado. Quien la pidió no la aprueba (segregación de funciones).
/// </summary>
public sealed class SalesApproval : TenantOwnedEntity<Guid>
{
    public const int NoteMaxLength = 500;

    private SalesApproval(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    public ApprovalKind Kind { get; private set; }

    /// <summary>Porcentaje (descuento) o importe (crédito) que se pidió.</summary>
    public decimal RequestedValue { get; private set; }

    /// <summary>Solo en crédito: moneda del importe.</summary>
    public string? Currency { get; private set; }

    public ApprovalStatus Status { get; private set; }

    public Guid RequestedBy { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public Guid? DecidedBy { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? Note { get; private set; }

    public static Result<SalesApproval> Request(
        Guid documentId, ApprovalKind kind, decimal value, string? currency, string? note, Guid userId, DateTimeOffset now)
    {
        if (note is { Length: > NoteMaxLength })
        {
            return Result.Failure<SalesApproval>(SalesErrors.NoteTooLong);
        }

        return Result.Success(new SalesApproval(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            Kind = kind,
            RequestedValue = value,
            Currency = kind == ApprovalKind.Credit ? currency : null,
            Status = ApprovalStatus.Pending,
            RequestedBy = userId,
            RequestedAt = now,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        });
    }

    public Result Approve(Guid userId, DateTimeOffset now) => Decide(ApprovalStatus.Approved, userId, now, null);

    public Result Reject(Guid userId, DateTimeOffset now, string? note) => Decide(ApprovalStatus.Rejected, userId, now, note);

    /// <summary>Si esta aprobación permite <paramref name="value"/> (en <paramref name="currency"/>, si es de crédito).</summary>
    public bool Covers(ApprovalKind kind, decimal value, string? currency = null) =>
        Status == ApprovalStatus.Approved && Kind == kind && value <= RequestedValue &&
        (kind != ApprovalKind.Credit || string.Equals(Currency, currency, StringComparison.Ordinal));

    private Result Decide(ApprovalStatus status, Guid userId, DateTimeOffset now, string? note)
    {
        if (Status != ApprovalStatus.Pending)
        {
            return Result.Failure(SalesErrors.ApprovalNotPending);
        }

        if (note is { Length: > NoteMaxLength })
        {
            return Result.Failure(SalesErrors.NoteTooLong);
        }

        (Status, DecidedBy, DecidedAt) = (status, userId, now);
        if (!string.IsNullOrWhiteSpace(note))
        {
            Note = note.Trim();
        }

        return Result.Success();
    }
}

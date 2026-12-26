using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Domain;

/// <summary>Caja: el cajón físico donde un cajero guarda el efectivo. Es de una sucursal y no sale de ella.</summary>
public sealed class CashRegister : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private CashRegister(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    /// <summary>Único en la sucursal, en mayúsculas.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public static Result<CashRegister> Create(Guid companyId, Guid branchId, string? code, string? name, bool isActive)
    {
        var register = new CashRegister(Guid.CreateVersion7()) { CompanyId = companyId, BranchId = branchId };
        var changed = register.Change(code, name, isActive);
        return changed.IsSuccess ? Result.Success(register) : Result.Failure<CashRegister>(changed.Error);
    }

    public Result Change(string? code, string? name, bool isActive)
    {
        var (newCode, newName) = (code?.Trim().ToUpperInvariant(), name?.Trim());
        if (newCode is not { Length: > 0 and <= CodeMaxLength } || newName is not { Length: > 0 and <= NameMaxLength })
        {
            return Result.Failure(ReceivablesErrors.RegisterInvalid);
        }

        (Code, Name, IsActive) = (newCode, newName, isActive);
        return Result.Success();
    }
}

/// <summary>
/// Turno de caja: desde que un cajero abre su caja hasta que la cierra. Tiene un solo responsable; una caja tiene a lo sumo un
/// turno abierto, y un cajero también (lo garantizan dos índices únicos).
/// </summary>
public sealed class CashSession : TenantOwnedEntity<Guid>
{
    public const int NoteMaxLength = 500;

    private CashSession(Guid id)
        : base(id)
    {
    }

    public Guid RegisterId { get; private set; }

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    /// <summary>Usuario que abrió: el único que registra movimientos y el que responde por la diferencia.</summary>
    public Guid CashierId { get; private set; }

    /// <summary>Fecha de apertura en la zona horaria de la sucursal.</summary>
    public DateOnly OpenedOn { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    /// <summary><c>null</c> mientras está abierto.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Fecha contable de las diferencias: el día del cierre en la zona de la sucursal.</summary>
    public DateOnly? ClosedOn { get; private set; }

    /// <summary>Lo que explica el cajero al cerrar.</summary>
    public string? ClosingNote { get; private set; }

    /// <summary>Alguna diferencia supera la tolerancia: la revisa otra persona.</summary>
    public bool NeedsReview { get; private set; }

    public Guid? ReviewedBy { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public string? ReviewNote { get; private set; }

    public bool IsOpen => ClosedAt is null;

    public CashSessionStatus Status => (ClosedAt, NeedsReview, ReviewedAt) switch
    {
        (null, _, _) => CashSessionStatus.Open,
        (_, true, null) => CashSessionStatus.PendingReview,
        (_, true, _) => CashSessionStatus.Reviewed,
        _ => CashSessionStatus.Closed,
    };

    public static CashSession Open(CashRegister register, Guid cashierId, DateOnly openedOn, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(register);
        return new CashSession(Guid.CreateVersion7())
        {
            RegisterId = register.Id,
            CompanyId = register.CompanyId,
            BranchId = register.BranchId,
            CashierId = cashierId,
            OpenedOn = openedOn,
            OpenedAt = now,
        };
    }

    /// <summary>Cierra con el resultado del conteo. Después solo cambia por la revisión.</summary>
    public Result Close(bool needsReview, string? note, DateOnly closedOn, DateTimeOffset now)
    {
        if (!IsOpen)
        {
            return Result.Failure(ReceivablesErrors.SessionClosed);
        }

        (ClosedAt, ClosedOn, NeedsReview, ClosingNote) = (now, closedOn, needsReview, string.IsNullOrWhiteSpace(note) ? null : note.Trim());
        return Result.Success();
    }

    /// <summary>Deja constancia de quién revisó la diferencia y qué concluyó; no cambia el conteo.</summary>
    public Result Review(Guid userId, string note, DateTimeOffset now)
    {
        if (Status != CashSessionStatus.PendingReview)
        {
            return Result.Failure(ReceivablesErrors.SessionNotPending);
        }

        if (userId == CashierId)
        {
            return Result.Failure(ReceivablesErrors.SessionReviewOwn);
        }

        if (note?.Trim() is not { Length: > 0 and <= NoteMaxLength } text)
        {
            return Result.Failure(ReceivablesErrors.CashNoteRequired);
        }

        (ReviewedBy, ReviewedAt, ReviewNote) = (userId, now, text);
        return Result.Success();
    }
}

public enum CashSessionStatus
{
    Open = 1,

    /// <summary>Cuadró, o la diferencia cabe en la tolerancia.</summary>
    Closed = 2,

    PendingReview = 3,

    Reviewed = 4,
}

/// <summary>Lo que se contó de una moneda al cerrar, frente a lo que debía haber. Inmutable.</summary>
public sealed class CashCount : TenantOwnedEntity<Guid>
{
    private CashCount(Guid id)
        : base(id)
    {
    }

    public Guid SessionId { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Base + cobros en efectivo (con sus impuestos sobre el pago) + entradas − salidas. Negativo si salió más de lo que había.</summary>
    public decimal Expected { get; private set; }

    public decimal Counted { get; private set; }

    /// <summary>Contado − esperado: positivo es sobrante y negativo, faltante.</summary>
    public decimal Difference { get; private set; }

    /// <summary>La diferencia en la moneda de la empresa con la tasa del día del cierre.</summary>
    public decimal DifferenceBase { get; private set; }

    /// <summary>Unidades de la moneda de la empresa por una de <see cref="Currency"/>.</summary>
    public decimal Rate { get; private set; }

    public Guid? RateId { get; private set; }

    /// <param name="difference">Contado − esperado, ya valorado.</param>
    public static CashCount Create(Guid sessionId, string currency, decimal expected, decimal counted, CashValue difference)
    {
        ArgumentNullException.ThrowIfNull(difference);
        return new(Guid.CreateVersion7())
        {
            SessionId = sessionId,
            Currency = currency,
            Expected = expected,
            Counted = counted,
            Difference = counted - expected,
            DifferenceBase = difference.Base,
            Rate = difference.Rate,
            RateId = difference.RateId,
        };
    }

    /// <summary>Si alguien más debe mirarla.</summary>
    public bool Exceeds(decimal tolerance) => Difference != 0 && Math.Abs(DifferenceBase) > tolerance;
}

/// <summary>Hacia dónde va el efectivo.</summary>
public enum CashMovementKind
{
    /// <summary>Base con la que se abre el turno.</summary>
    Opening = 1,

    /// <summary>Entrada que no es un cobro.</summary>
    In = 2,

    /// <summary>Salida: consignación, gasto menor.</summary>
    Out = 3,
}

/// <summary>Efectivo que entra o sale de un turno sin ser un cobro. Inmutable: un error se corrige con el movimiento contrario.</summary>
public sealed class CashMovement : TenantOwnedEntity<Guid>
{
    public const int ConceptMaxLength = 30;
    public const int NoteMaxLength = 500;

    private CashMovement(Guid id)
        : base(id)
    {
    }

    public Guid SessionId { get; private set; }

    public CashMovementKind Kind { get; private set; }

    /// <summary>Por qué entra o sale (<see cref="CashConcepts"/>).</summary>
    public string Concept { get; private set; } = string.Empty;

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Siempre positivo: el sentido lo da <see cref="Kind"/>.</summary>
    public decimal Amount { get; private set; }

    /// <summary>Explicación; solo la base de apertura no la lleva.</summary>
    public string? Note { get; private set; }

    /// <summary>Fecha contable: el día en la zona de la sucursal. Un turno puede pasar de medianoche.</summary>
    public DateOnly PostingDate { get; private set; }

    /// <summary>Valor en la moneda de la empresa con la tasa de ese día.</summary>
    public decimal BaseAmount { get; private set; }

    /// <summary>Unidades de la moneda de la empresa por una de <see cref="Currency"/>.</summary>
    public decimal Rate { get; private set; }

    public Guid? RateId { get; private set; }

    public static CashMovement Opening(Guid sessionId, CashAmount amount, CashValue value, DateOnly postingDate)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(value);
        return New(sessionId, CashMovementKind.Opening, CashConcepts.Opening, amount, value, postingDate, null);
    }

    public static Result<CashMovement> Create(
        Guid sessionId, CashMovementKind kind, string concept, CashAmount amount, CashValue value, DateOnly postingDate, string? note)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(value);
        if (!CashConcepts.Of(kind).Contains(concept, StringComparer.Ordinal))
        {
            return Result.Failure<CashMovement>(ReceivablesErrors.CashConceptInvalid.With("concept", concept));
        }

        var text = note?.Trim();
        return text is { Length: > 0 and <= NoteMaxLength }
            ? Result.Success(New(sessionId, kind, concept, amount, value, postingDate, text))
            : Result.Failure<CashMovement>(ReceivablesErrors.CashNoteRequired);
    }

    private static CashMovement New(
        Guid sessionId, CashMovementKind kind, string concept, CashAmount amount, CashValue value, DateOnly postingDate, string? note) =>
        new(Guid.CreateVersion7())
        {
            SessionId = sessionId, Kind = kind, Concept = concept, Currency = amount.Currency, Amount = amount.Amount, Note = note,
            PostingDate = postingDate, BaseAmount = value.Base, Rate = value.Rate, RateId = value.RateId,
        };
}

/// <summary>Un importe llevado a la moneda de la empresa.</summary>
/// <param name="Base">Con el signo del importe.</param>
/// <param name="Rate">Unidades de la moneda de la empresa por una de la original.</param>
/// <param name="RateId"><c>null</c> si ya estaba en la moneda de la empresa.</param>
public sealed record CashValue(decimal Base, decimal Rate, Guid? RateId);

/// <summary>Efectivo en una moneda.</summary>
public sealed record CashAmount
{
    private CashAmount(string currency, decimal amount) => (Currency, Amount) = (currency, amount);

    public string Currency { get; }

    public decimal Amount { get; }

    /// <param name="currency">Código ISO 4217 de una moneda que existe.</param>
    /// <param name="amount">Positivo y con los decimales de la moneda.</param>
    /// <param name="decimalPlaces">Decimales de la moneda.</param>
    public static Result<CashAmount> Create(string currency, decimal amount, int decimalPlaces) =>
        amount > 0 && decimal.Round(amount, decimalPlaces) == amount
            ? Result.Success(new CashAmount(currency, amount))
            : Result.Failure<CashAmount>(ReceivablesErrors.CashAmountInvalid.With("currency", currency));

    /// <summary>Lo contado al cerrar: además, puede ser cero.</summary>
    public static Result<CashAmount> Counted(string currency, decimal amount, int decimalPlaces) =>
        amount == 0 ? Result.Success(new CashAmount(currency, 0m)) : Create(currency, amount, decimalPlaces);
}

/// <summary>Conceptos de los movimientos de caja. Sus códigos son contrato público.</summary>
public static class CashConcepts
{
    public const string Opening = "opening";

    /// <summary>Entrada: más cambio o fondo para la caja, del efectivo de la propia empresa.</summary>
    public const string Replenishment = "replenishment";

    /// <summary>Salida: efectivo que se lleva al banco.</summary>
    public const string BankDeposit = "bank_deposit";

    /// <summary>Salida: gasto menor.</summary>
    public const string Expense = "expense";

    public const string Other = "other";

    /// <summary>Los que admite cada sentido. La base solo se registra al abrir.</summary>
    public static IReadOnlyList<string> Of(CashMovementKind kind) => kind switch
    {
        CashMovementKind.In => [Replenishment, Other],
        CashMovementKind.Out => [BankDeposit, Expense, Other],
        _ => [],
    };
}

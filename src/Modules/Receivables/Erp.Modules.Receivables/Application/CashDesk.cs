using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Parameters;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Application;

/// <summary>Efectivo que declara quien abre o mueve la caja.</summary>
/// <param name="Currency"><c>null</c> = la de la empresa.</param>
internal sealed record CashAmountInput(string? Currency, decimal Amount);

/// <summary>Cajas y turnos en la base.</summary>
internal interface ICashStore
{
    /// <summary>La caja, sin seguimiento; <c>null</c> si no existe.</summary>
    Task<CashRegister?> FindRegisterAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>El turno, sin seguimiento; <c>null</c> si no existe.</summary>
    Task<CashSession?> FindSessionAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Trabaja con la caja bloqueada hasta el final de la transacción; <c>null</c> si no existe.
    /// </summary>
    /// <param name="exclusive">Para cambiarla. Sin esto solo se impide que otro la cambie: varios pueden abrir turnos a la vez.</param>
    Task<Result<T>> WithRegisterAsync<T>(
        Guid id, bool exclusive, Func<CashRegister?, CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken);

    /// <summary>Trabaja con el turno bloqueado hasta el final de la transacción.</summary>
    /// <param name="exclusive">Para cerrarlo o revisarlo: espera a los cobros y movimientos en curso. Sin esto solo impide que se cierre.</param>
    Task<Result<T>> WithSessionAsync<T>(
        Guid id, bool exclusive, Func<CashSession?, CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken);

    /// <summary>Efectivo que debería haber en cada moneda que se movió en el turno. Con él bloqueado ya no cambia.</summary>
    Task<IReadOnlyDictionary<string, decimal>> ExpectedAsync(Guid sessionId, CancellationToken cancellationToken);

    Task<bool> HasOpenSessionAsync(Guid registerId, CancellationToken cancellationToken);

    void Add(object entity);

    void ExpectRowVersion(CashRegister register, uint rowVersion);

    /// <summary>Guarda; un código, una caja o un cajero ya ocupados son un error de negocio.</summary>
    Task<Result> SaveAsync(CancellationToken cancellationToken);
}

/// <summary>Cajas, apertura de turnos y efectivo que entra o sale sin ser un cobro (ADR-0033).</summary>
internal sealed class CashDesk(
    ICashStore store, LedgerRates rates, IParameters parameters, IOrganizationDirectory organization, IAccessControl access, ICurrentUser user,
    TimeProvider clock)
{
    /// <summary>Monedas distintas que se pueden declarar al abrir.</summary>
    public const int MaxCurrencies = 20;

    public async Task<Result<Guid>> CreateRegisterAsync(
        Guid branchId, string? code, string? name, bool isActive, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(
            ReceivablesPermissions.CashRegisterManage, ReceivablesAccess.Branch(branchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<Guid>(allowed.Error);
        }

        if (await organization.FindBranchAsync(branchId, cancellationToken) is not { IsActive: true } branch)
        {
            return Result.Failure<Guid>(ReceivablesErrors.BranchNotFound);
        }

        var created = CashRegister.Create(branch.CompanyId, branchId, code, name, isActive);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        store.Add(created.Value);
        var saved = await store.SaveAsync(cancellationToken);
        return saved.IsSuccess ? Result.Success(created.Value.Id) : Result.Failure<Guid>(saved.Error);
    }

    public async Task<Result<Guid>> UpdateRegisterAsync(
        Guid id, string? code, string? name, bool isActive, uint rowVersion, CancellationToken cancellationToken)
    {
        var allowed = await AuthorizeRegisterAsync(id, ReceivablesPermissions.CashRegisterManage, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<Guid>(allowed.Error);
        }

        return await store.WithRegisterAsync<Guid>(
            id,
            exclusive: true,
            async (register, ct) =>
            {
                if (register is null)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.RegisterNotFound);
                }

                if (register.IsActive && !isActive && await store.HasOpenSessionAsync(id, ct))
                {
                    return Result.Failure<Guid>(ReceivablesErrors.RegisterInUse);
                }

                store.ExpectRowVersion(register, rowVersion);
                var changed = register.Change(code, name, isActive);
                changed = changed.IsSuccess ? await store.SaveAsync(ct) : changed;
                return changed.IsSuccess ? Result.Success(id) : Result.Failure<Guid>(changed.Error);
            },
            cancellationToken);
    }

    /// <summary>Abre el turno de quien llama en esa caja, con la base que declara (puede no haber).</summary>
    public async Task<Result<Guid>> OpenAsync(Guid registerId, IReadOnlyList<CashAmountInput> opening, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(opening);
        var allowed = await AuthorizeRegisterAsync(registerId, ReceivablesPermissions.CashSessionOperate, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<Guid>(allowed.Error);
        }

        if (await organization.FindBranchAsync(allowed.Value.BranchId, cancellationToken) is not { IsActive: true } branch)
        {
            return Result.Failure<Guid>(ReceivablesErrors.BranchNotFound);
        }

        var amounts = await AmountsAsync(opening, branch, CashAmount.Create, cancellationToken);
        if (amounts.IsFailure)
        {
            return Result.Failure<Guid>(amounts.Error);
        }

        var values = new List<(CashAmount Amount, CashValue Value)>();
        foreach (var amount in amounts.Value)
        {
            var value = await ValueAsync(amount.Amount, amount.Currency, branch, cancellationToken);
            if (value.IsFailure)
            {
                return Result.Failure<Guid>(value.Error);
            }

            values.Add((amount, value.Value));
        }

        return await store.WithRegisterAsync<Guid>(
            registerId,
            exclusive: false,
            async (register, ct) =>
            {
                if (register is not { IsActive: true })
                {
                    return Result.Failure<Guid>(register is null ? ReceivablesErrors.RegisterNotFound : ReceivablesErrors.RegisterInactive);
                }

                var session = CashSession.Open(register, user.UserId, branch.Today, clock.GetUtcNow());
                store.Add(session);
                values.ForEach(v => store.Add(CashMovement.Opening(session.Id, v.Amount, v.Value, branch.Today)));
                var saved = await store.SaveAsync(ct);
                return saved.IsSuccess ? Result.Success(session.Id) : Result.Failure<Guid>(saved.Error);
            },
            cancellationToken);
    }

    /// <summary>
    /// Registra una entrada o salida en el turno abierto de quien llama; el de otro "no existe". No avisa si sale más de lo que
    /// debería haber: revelaría al cajero el valor esperado antes de contar.
    /// </summary>
    public async Task<Result<Guid>> MoveAsync(
        Guid sessionId, CashMovementKind kind, string concept, CashAmountInput input, string? note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var own = await OwnSessionBranchAsync(sessionId, cancellationToken);
        if (own.IsFailure)
        {
            return Result.Failure<Guid>(own.Error);
        }

        var amount = await AmountAsync(input, own.Value, CashAmount.Create, cancellationToken);
        if (amount.IsFailure)
        {
            return Result.Failure<Guid>(amount.Error);
        }

        var value = await ValueAsync(amount.Value.Amount, amount.Value.Currency, own.Value, cancellationToken);
        if (value.IsFailure)
        {
            return Result.Failure<Guid>(value.Error);
        }

        var movement = CashMovement.Create(sessionId, kind, concept, amount.Value, value.Value, own.Value.Today, note);
        if (movement.IsFailure)
        {
            return Result.Failure<Guid>(movement.Error);
        }

        return await store.WithSessionAsync<Guid>(
            sessionId,
            exclusive: false,
            async (session, ct) =>
            {
                if (session is not { IsOpen: true })
                {
                    return Result.Failure<Guid>(session is null ? ReceivablesErrors.SessionNotFound : ReceivablesErrors.SessionClosed);
                }

                store.Add(movement.Value);
                var saved = await store.SaveAsync(ct);
                return saved.IsSuccess ? Result.Success(movement.Value.Id) : Result.Failure<Guid>(saved.Error);
            },
            cancellationToken);
    }

    /// <summary>
    /// Cierra el turno abierto de quien llama con lo que contó, sin haber visto lo esperado. Los cobros que estaban a medias se
    /// esperan; los que lleguen después ya no entran en este turno.
    /// </summary>
    public async Task<Result<Guid>> CloseAsync(
        Guid sessionId, IReadOnlyList<CashAmountInput> counts, string? note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counts);
        var own = await OwnSessionBranchAsync(sessionId, cancellationToken);
        if (own.IsFailure)
        {
            return Result.Failure<Guid>(own.Error);
        }

        var branch = own.Value;
        var counted = await AmountsAsync(counts, branch, CashAmount.Counted, cancellationToken);
        if (counted.IsFailure)
        {
            return Result.Failure<Guid>(counted.Error);
        }

        var tolerance = await parameters.GetAsync(
            ReceivablesParameters.CashTolerance, ParameterScope.Branch(branch.CompanyId, branch.Id), cancellationToken);
        return await store.WithSessionAsync<Guid>(
            sessionId,
            exclusive: true,
            async (session, ct) =>
            {
                if (session is not { IsOpen: true })
                {
                    return Result.Failure<Guid>(session is null ? ReceivablesErrors.SessionNotFound : ReceivablesErrors.SessionClosed);
                }

                var expected = await store.ExpectedAsync(sessionId, ct);
                var missing = expected.Keys.Except(counted.Value.Select(c => c.Currency), StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                if (missing.Count > 0)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.CashCountMissing.With("currencies", string.Join(", ", missing)));
                }

                var needsReview = false;
                foreach (var amount in counted.Value)
                {
                    var due = expected.GetValueOrDefault(amount.Currency);
                    var value = await ValueAsync(amount.Amount - due, amount.Currency, branch, ct);
                    if (value.IsFailure)
                    {
                        return Result.Failure<Guid>(value.Error);
                    }

                    var count = CashCount.Create(sessionId, amount.Currency, due, amount.Amount, value.Value);
                    needsReview |= count.Exceeds(tolerance);
                    store.Add(count);
                }

                var closed = session.Close(needsReview, note, branch.Today, clock.GetUtcNow());
                closed = closed.IsSuccess ? await store.SaveAsync(ct) : closed;
                return closed.IsSuccess ? Result.Success(sessionId) : Result.Failure<Guid>(closed.Error);
            },
            cancellationToken);
    }

    /// <summary>Otra persona revisa la diferencia de un turno cerrado y deja su conclusión.</summary>
    public async Task<Result<Guid>> ReviewAsync(Guid sessionId, string note, CancellationToken cancellationToken)
    {
        var found = await store.FindSessionAsync(sessionId, cancellationToken);
        if (found is null ||
            (await access.AuthorizeAsync(ReceivablesPermissions.CashSessionRead, ReceivablesAccess.Branch(found.BranchId), cancellationToken)).IsFailure)
        {
            return Result.Failure<Guid>(ReceivablesErrors.SessionNotFound);
        }

        var allowed = await access.AuthorizeAsync(
            ReceivablesPermissions.CashSessionReview, ReceivablesAccess.Branch(found.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<Guid>(allowed.Error);
        }

        return await store.WithSessionAsync<Guid>(
            sessionId,
            exclusive: true,
            async (session, ct) =>
            {
                var reviewed = session?.Review(user.UserId, note, clock.GetUtcNow()) ?? Result.Failure(ReceivablesErrors.SessionNotFound);
                reviewed = reviewed.IsSuccess ? await store.SaveAsync(ct) : reviewed;
                return reviewed.IsSuccess ? Result.Success(sessionId) : Result.Failure<Guid>(reviewed.Error);
            },
            cancellationToken);
    }

    /// <summary>La sucursal del turno, si es de quien llama (si no, "no existe") y todavía puede operar en ella.</summary>
    private async Task<Result<BranchDto>> OwnSessionBranchAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await store.FindSessionAsync(sessionId, cancellationToken);
        if (session is null || session.CashierId != user.UserId)
        {
            return Result.Failure<BranchDto>(ReceivablesErrors.SessionNotFound);
        }

        var allowed = await access.AuthorizeAsync(
            ReceivablesPermissions.CashSessionOperate, ReceivablesAccess.Branch(session.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<BranchDto>(allowed.Error);
        }

        return await organization.FindBranchAsync(session.BranchId, cancellationToken) is { } branch
            ? Result.Success(branch)
            : Result.Failure<BranchDto>(ReceivablesErrors.BranchNotFound);
    }

    /// <summary>
    /// El importe en la moneda de la empresa con la tasa de hoy. Como en un recibo, sin tasa es un error; también si el importe es cero:
    /// si solo fallara habiendo diferencia, el error la revelaría a quien cuenta.
    /// </summary>
    private async Task<Result<CashValue>> ValueAsync(decimal amount, string currency, BranchDto branch, CancellationToken cancellationToken)
    {
        var converted = await rates.ConvertAsync(
            amount == 0 ? 1m : Math.Abs(amount), currency, branch.CompanyBaseCurrency, branch.Today, LedgerMath.BaseDecimals, cancellationToken);
        return converted.IsSuccess
            ? Result.Success(new CashValue(Math.Sign(amount) * converted.Value.Amount, converted.Value.Rate, converted.Value.RateId))
            : Result.Failure<CashValue>(converted.Error);
    }

    /// <summary>La caja, si se puede ver en su sucursal (si no, "no existe") y se tiene ese permiso en ella.</summary>
    private async Task<Result<CashRegister>> AuthorizeRegisterAsync(Guid id, string permission, CancellationToken cancellationToken)
    {
        var register = await store.FindRegisterAsync(id, cancellationToken);
        if (register is null ||
            (await access.AuthorizeAsync(ReceivablesPermissions.CashRegisterRead, ReceivablesAccess.Branch(register.BranchId), cancellationToken)).IsFailure)
        {
            return Result.Failure<CashRegister>(ReceivablesErrors.RegisterNotFound);
        }

        var allowed = await access.AuthorizeAsync(permission, ReceivablesAccess.Branch(register.BranchId), cancellationToken);
        return allowed.IsSuccess ? Result.Success(register) : Result.Failure<CashRegister>(allowed.Error);
    }

    /// <summary>Los importes, uno por moneda.</summary>
    private async Task<Result<List<CashAmount>>> AmountsAsync(
        IReadOnlyList<CashAmountInput> inputs, BranchDto branch, Func<string, decimal, int, Result<CashAmount>> create,
        CancellationToken cancellationToken)
    {
        var amounts = new List<CashAmount>();
        foreach (var input in inputs)
        {
            var amount = await AmountAsync(input, branch, create, cancellationToken);
            if (amount.IsFailure)
            {
                return Result.Failure<List<CashAmount>>(amount.Error);
            }

            if (amounts.Exists(a => a.Currency == amount.Value.Currency))
            {
                return Result.Failure<List<CashAmount>>(ReceivablesErrors.CashCurrencyRepeated.With("currency", amount.Value.Currency));
            }

            amounts.Add(amount.Value);
        }

        return Result.Success(amounts);
    }

    private async Task<Result<CashAmount>> AmountAsync(
        CashAmountInput input, BranchDto branch, Func<string, decimal, int, Result<CashAmount>> create, CancellationToken cancellationToken)
    {
        var currency = await rates.CurrencyAsync(input.Currency ?? branch.CompanyBaseCurrency, cancellationToken);
        return currency is null
            ? Result.Failure<CashAmount>(ReceivablesErrors.CurrencyUnknown.With("currency", input.Currency))
            : create(currency.Code, input.Amount, currency.DecimalPlaces);
    }
}

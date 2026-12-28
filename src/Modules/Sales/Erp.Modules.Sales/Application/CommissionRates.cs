using Erp.BuildingBlocks.Errors;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Porcentajes de comisión guardados.</summary>
internal interface ICommissionRateStore
{
    Task<CommissionRate?> FindAsync(Guid companyId, Guid rateId, CancellationToken cancellationToken);

    /// <summary>Todos los del vendedor en la empresa; <c>null</c> = los generales.</summary>
    Task<IReadOnlyList<CommissionRate>> ListAsync(Guid companyId, Guid? salespersonId, CancellationToken cancellationToken);

    void Add(CommissionRate rate);

    void ExpectVersion(CommissionRate rate, uint version);

    uint VersionOf(CommissionRate rate);

    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>De a uno por empresa y vendedor: dos cambios a la vez no pueden dejar dos porcentajes para el mismo día.</summary>
    Task<T> ExecuteExclusivelyAsync<T>(
        Guid companyId, Guid? salespersonId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

/// <summary>Define los porcentajes de comisión. No comprueba permisos: ya lo hizo el endpoint, sobre la empresa.</summary>
internal sealed class CommissionRates(ICommissionRateStore rates, IPartiesApi parties, IOrganizationDirectory organization, TimeProvider clock)
{
    public async Task<Result<CommissionRate>> RegisterAsync(CommissionRateData data, CancellationToken cancellationToken)
    {
        if (await TodayAsync(data.CompanyId, cancellationToken) is not { } today)
        {
            return Result.Failure<CommissionRate>(CommissionErrors.CompanyNotFound);
        }

        if (data.SalespersonId is { } salesperson && !await parties.CanSellAsync(salesperson, data.CompanyId, cancellationToken))
        {
            return Result.Failure<CommissionRate>(SalesErrors.SalespersonInvalid);
        }

        return await rates.ExecuteExclusivelyAsync(
            data.CompanyId,
            data.SalespersonId,
            async ct =>
            {
                var registered = CommissionRate.Register(await rates.ListAsync(data.CompanyId, data.SalespersonId, ct), data, today);
                if (registered.IsSuccess)
                {
                    rates.Add(registered.Value);
                    await rates.SaveAsync(ct);
                }

                return registered;
            },
            cancellationToken);
    }

    public async Task<Result<CommissionRate>> EndAsync(
        Guid companyId, Guid rateId, DateOnly? validTo, uint? version, CancellationToken cancellationToken)
    {
        if (await TodayAsync(companyId, cancellationToken) is not { } today)
        {
            return Result.Failure<CommissionRate>(CommissionErrors.CompanyNotFound);
        }

        // Sin la versión que se leyó es un conflicto: alguien más pudo cambiarlo.
        var expected = version ?? throw new DomainException(CommonErrors.ConcurrencyConflict);
        return await ChangeAsync(companyId, rateId, expected, (rate, history) => rate.End(history, validTo, today), cancellationToken);
    }

    /// <summary>Se registró por error. Lo que ya se facturó con él conserva su comisión.</summary>
    public Task<Result<CommissionRate>> VoidAsync(Guid companyId, Guid rateId, CancellationToken cancellationToken) =>
        ChangeAsync(
            companyId,
            rateId,
            null,
            (rate, _) =>
            {
                rate.Void();
                return Result.Success();
            },
            cancellationToken);

    /// <summary>La más atrasada de sus sucursales: con varias zonas horarias, en alguna todavía es ese día.</summary>
    private async Task<DateOnly?> TodayAsync(Guid companyId, CancellationToken cancellationToken) =>
        await organization.FindCompanyAsync(companyId, cancellationToken) is not { } company ? null
        : company.Branches.Count > 0 ? company.Branches.Min(b => b.Today)
        : DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private async Task<Result<CommissionRate>> ChangeAsync(
        Guid companyId, Guid rateId, uint? version, Func<CommissionRate, IReadOnlyList<CommissionRate>, Result> change,
        CancellationToken cancellationToken)
    {
        if (await rates.FindAsync(companyId, rateId, cancellationToken) is not { } rate)
        {
            return Result.Failure<CommissionRate>(CommissionErrors.RateNotFound);
        }

        return await rates.ExecuteExclusivelyAsync(
            companyId,
            rate.SalespersonId,
            async ct =>
            {
                if (version is { } expected)
                {
                    rates.ExpectVersion(rate, expected);
                }

                var changed = change(rate, await rates.ListAsync(companyId, rate.SalespersonId, ct));
                if (changed.IsFailure)
                {
                    return Result.Failure<CommissionRate>(changed.Error);
                }

                await rates.SaveAsync(ct);
                return Result.Success(rate);
            },
            cancellationToken);
    }
}

internal static class SalespersonExtensions
{
    /// <summary>Si es un vendedor activo, común a todas las empresas o de la que vende.</summary>
    public static async Task<bool> CanSellAsync(this IPartiesApi parties, Guid partyId, Guid companyId, CancellationToken cancellationToken) =>
        await parties.FindAsync(partyId, cancellationToken) is { IsActive: true } party &&
        party.Roles.Contains(PartyRoles.Salesperson) &&
        (party.CompanyId is null || party.CompanyId == companyId);
}

using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Rates;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Domain;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Currencies.Application;

/// <summary>Tipo de tasa tal como lo ve el tenant: los comunes existen aunque nunca se hayan configurado.</summary>
/// <param name="RowVersion"><c>null</c> si aún no se configuró.</param>
internal sealed record RateTypeView(string Code, string? Name, string? ProviderCode, uint? RowVersion);

/// <summary>Monedas habilitadas y tipos de tasa.</summary>
internal sealed class CurrencySettings(
    ICurrencySettingsRepository repository,
    IEntitlements entitlements,
    ITenantContext tenant,
    IEnumerable<IExchangeRateProvider> providers,
    LocalizationRegistry packages,
    ITenantCountries countries)
{
    public const string MultiCurrencyFeature = "multi_currency";

    /// <summary>Fuentes de tasas que el tenant puede elegir: las de sus países y las que no son de ninguno.</summary>
    public async Task<IReadOnlyList<string>> ListProvidersAsync(CancellationToken cancellationToken)
    {
        var offered = await countries.GetAsync(cancellationToken);
        return [.. providers.Where(p => offered.Include(packages.CountryOf(p))).Select(p => p.Code).Order(StringComparer.Ordinal)];
    }

    /// <summary>Habilita una moneda o cambia su configuración.</summary>
    /// <param name="rowVersion"><c>null</c> al habilitarla por primera vez.</param>
    public Task<Result<EnabledCurrency>> SaveCurrencyAsync(
        string code, int? decimalPlaces, RoundingPolicy rounding, bool isActive, uint? rowVersion, CancellationToken cancellationToken) =>
        repository.ExecuteExclusivelyAsync(
            async ct =>
            {
                var all = await repository.ListCurrenciesAsync(ct);
                var currency = all.FirstOrDefault(c => c.Code == code);

                // Solo al habilitar: quien bajó de plan con varias puede seguir editando y deshabilitando las que tenía.
                if (isActive && currency is not { IsActive: true } && all.Any(c => c.IsActive) && !await HasMultiCurrencyAsync(ct))
                {
                    return Result.Failure<EnabledCurrency>(CurrencyErrors.MultiCurrencyRequired);
                }

                if (currency is null)
                {
                    var created = EnabledCurrency.Create(code, decimalPlaces, rounding, isActive);
                    if (created.IsFailure)
                    {
                        return created;
                    }

                    currency = created.Value;
                    repository.Add(currency);
                }
                else
                {
                    ExpectRowVersion(currency, rowVersion);
                    var changed = currency.Change(decimalPlaces ?? currency.DecimalPlaces, rounding, isActive);
                    if (changed.IsFailure)
                    {
                        return Result.Failure<EnabledCurrency>(changed.Error);
                    }
                }

                await repository.SaveChangesAsync(ct);
                return Result.Success(currency);
            },
            cancellationToken);

    public async Task<IReadOnlyList<RateTypeView>> ListRateTypesAsync(CancellationToken cancellationToken)
    {
        var saved = (await repository.ListRateTypesAsync(cancellationToken)).ToDictionary(t => t.Code, StringComparer.Ordinal);
        return
        [
            .. RateTypes.Standard.Select(code => saved.TryGetValue(code, out var type) ? View(type) : new RateTypeView(code, null, null, null)),
            .. saved.Values.Where(t => !RateTypes.Standard.Contains(t.Code)).OrderBy(t => t.Name, StringComparer.Ordinal).Select(View),
        ];
    }

    /// <summary>Crea un tipo propio o cambia el nombre o la fuente de uno existente.</summary>
    public Task<Result<RateTypeView>> SaveRateTypeAsync(
        string code, string? name, string? providerCode, uint? rowVersion, CancellationToken cancellationToken) =>
        repository.ExecuteExclusivelyAsync(
            async ct =>
            {
                var type = (await repository.ListRateTypesAsync(ct)).FirstOrDefault(t => t.Code == code);

                // La que ya tenía se puede conservar aunque su paquete de país no esté instalado.
                if (providerCode is not null && providerCode != type?.ProviderCode &&
                    !(await ListProvidersAsync(ct)).Contains(providerCode, StringComparer.Ordinal))
                {
                    return Result.Failure<RateTypeView>(CurrencyErrors.ProviderNotFound);
                }

                if (type is null)
                {
                    var created = RateType.Create(code, name, providerCode);
                    if (created.IsFailure)
                    {
                        return Result.Failure<RateTypeView>(created.Error);
                    }

                    type = created.Value;
                    repository.Add(type);
                }
                else
                {
                    ExpectRowVersion(type, rowVersion);
                    var changed = type.Change(name, providerCode);
                    if (changed.IsFailure)
                    {
                        return Result.Failure<RateTypeView>(changed.Error);
                    }
                }

                await repository.SaveChangesAsync(ct);
                return Result.Success(View(type));
            },
            cancellationToken);

    private async Task<bool> HasMultiCurrencyAsync(CancellationToken cancellationToken) =>
        tenant.TenantId is { } id && (await entitlements.GetAsync(id, cancellationToken)).HasFeature(MultiCurrencyFeature);

    /// <summary>Sin versión, quien guarda creía que aún no existía: alguien se adelantó.</summary>
    private void ExpectRowVersion(object entity, uint? rowVersion) =>
        repository.ExpectRowVersion(entity, rowVersion ?? throw new DomainException(CommonErrors.ConcurrencyConflict));

    private RateTypeView View(RateType type) => new(type.Code, type.Name, type.ProviderCode, repository.GetRowVersion(type));
}

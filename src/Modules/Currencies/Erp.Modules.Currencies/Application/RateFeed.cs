using Erp.Localization.Abstractions.Rates;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Currencies.Application;

/// <summary>
/// Una pasada del trabajo programado: consulta una vez cada fuente elegida por algún tenant, fuera de transacción, y reparte sus tasas
/// entre ellos. Repetirla, o hacerla desde dos workers a la vez, no duplica nada.
/// </summary>
internal sealed partial class RateFeed(
    IEnumerable<IExchangeRateProvider> providers,
    IServiceScopeFactory scopes,
    TenantScopeFactory tenants,
    IOptions<CurrenciesOptions> options,
    TimeProvider clock,
    ILogger<RateFeed> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!providers.Any())
        {
            return;
        }

        // Primero, qué fuentes eligió alguien: la de un país que nadie usa no se consulta ni deja errores en el log.
        var chosen = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var tenantId in await ListTenantsAsync(cancellationToken))
        {
            if (await InTenantAsync(tenantId, (services, ct) => ChosenAsync(services, tenantId, ct), cancellationToken) is { Count: > 0 } codes)
            {
                chosen.Add(tenantId, codes);
            }
        }

        var published = await FetchAsync([.. chosen.Values.SelectMany(codes => codes)], cancellationToken);
        foreach (var tenantId in chosen.Where(c => c.Value.Any(published.ContainsKey)).Select(c => c.Key))
        {
            var saved = await InTenantAsync(
                tenantId, (services, ct) => services.GetRequiredService<ProvidedRateWriter>().SaveAsync(published, ct), cancellationToken);
            if (saved > 0)
            {
                LogSaved(logger, saved, tenantId);
            }
        }
    }

    /// <summary>Lo que devuelva el trabajo, o el valor por defecto si falla.</summary>
    private async Task<T?> InTenantAsync<T>(
        Guid tenantId, Func<IServiceProvider, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await tenants.ExecuteAsync(tenantId, work, cancellationToken);
        }
#pragma warning disable CA1031 // Un tenant que falla no deja sin tasas a los demás; se reintenta en la siguiente pasada.
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogTenantFailed(logger, ex, tenantId);
            return default;
        }
    }

    private async Task<Dictionary<string, IReadOnlyList<ProvidedRate>>> FetchAsync(HashSet<string> chosen, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var feed = options.Value.RateFeed;
        var published = new Dictionary<string, IReadOnlyList<ProvidedRate>>(StringComparer.Ordinal);
        foreach (var provider in providers.Where(p => chosen.Contains(p.Code)))
        {
            try
            {
                published[provider.Code] = await provider.GetRatesAsync(
                    today.AddDays(-feed.LookbackDays), today.AddDays(feed.LookaheadDays), cancellationToken);
            }
#pragma warning disable CA1031 // Una fuente caída no detiene a las otras; sus días se recuperan en otra pasada.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogProviderFailed(logger, ex, provider.Code);
            }
        }

        return published;
    }

    private async Task<IReadOnlyList<Guid>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IActiveTenants>().ListAsync(cancellationToken);
    }

    /// <summary>Fuentes que eligió el tenant; ninguna si su plan no incluye varias monedas.</summary>
    private static async Task<IReadOnlyList<string>> ChosenAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        var entitlements = await services.GetRequiredService<IEntitlements>().GetAsync(tenantId, cancellationToken);
        return entitlements.HasModule(CurrenciesModule.ModuleName) && entitlements.HasFeature(CurrencySettings.MultiCurrencyFeature)
            ? [.. (await services.GetRequiredService<CurrencySettings>().ListRateTypesAsync(cancellationToken)).Select(t => t.ProviderCode).OfType<string>()]
            : [];
    }

    [LoggerMessage(EventId = 5201, Level = LogLevel.Information, Message = "Se guardaron {Count} tasas automáticas del tenant {TenantId}.")]
    private static partial void LogSaved(ILogger logger, int count, Guid tenantId);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Error, Message = "No se pudieron guardar las tasas automáticas del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Error, Message = "Falló la fuente de tasas {Provider}.")]
    private static partial void LogProviderFailed(ILogger logger, Exception exception, string provider);
}

/// <summary>Guarda en el tenant actual las tasas de las fuentes que eligió.</summary>
internal sealed partial class ProvidedRateWriter(
    IExchangeRateRepository rates,
    CurrencySettings settings,
    ExchangeRateAdministration administration,
    ILogger<ProvidedRateWriter> logger)
{
    public async Task<int> SaveAsync(
        IReadOnlyDictionary<string, IReadOnlyList<ProvidedRate>> published, CancellationToken cancellationToken)
    {
        var offered = (await settings.ListRateTypesAsync(cancellationToken))
            .Where(t => t.ProviderCode is not null && published.ContainsKey(t.ProviderCode))
            .SelectMany(t => published[t.ProviderCode!].Select(r => (
                Provider: t.ProviderCode!, Slot: new RateSlot(r.From, r.To, t.Code, r.ValueDate, r.ValueTime), r.Rate)))
            .ToList();
        return offered.Count == 0
            ? 0
            : await rates.ExecuteExclusivelyAsync(ct => SaveAsync(offered, ct), cancellationToken);
    }

    private async Task<int> SaveAsync(List<(string Provider, RateSlot Slot, decimal Rate)> offered, CancellationToken cancellationToken)
    {
        var rules = await administration.LoadRulesAsync(cancellationToken);
        var current = (await rates.ListCurrentAsync(offered.Min(r => r.Slot.ValueDate), offered.Max(r => r.Slot.ValueDate), cancellationToken))
            .ToDictionary(r => r.Slot);
        var saved = 0;

        // Las monedas que el tenant no usa se ignoran sin avisar: una fuente publica muchas.
        foreach (var (provider, slot, value) in offered.Where(r => rules.Currencies.Contains(r.Slot.From) && rules.Currencies.Contains(r.Slot.To)))
        {
            var existing = current.GetValueOrDefault(slot);
            ExchangeRate? rate;
            if (existing is not null)
            {
                rate = existing.Refresh(value, provider);
            }
            else
            {
                var error = rules.Check(slot);
                var created = error is null ? ExchangeRate.Register(slot, value, provider, null) : null;
                if (created is not { IsSuccess: true })
                {
                    LogSkipped(logger, slot.From, slot.To, slot.ValueDate, provider, (error ?? created!.Error).Code);
                    continue;
                }

                rate = created.Value;
            }

            if (rate is not null)
            {
                rates.Add(rate);
                current[slot] = rate;
                saved++;
            }
        }

        await rates.SaveChangesAsync(cancellationToken);
        return saved;
    }

    [LoggerMessage(EventId = 5204, Level = LogLevel.Warning, Message = "Se descartó la tasa {From}/{To} del {Date} de {Provider}: {Reason}.")]
    private static partial void LogSkipped(ILogger logger, string from, string to, DateOnly date, string provider, string reason);
}

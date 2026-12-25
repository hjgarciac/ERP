using System.Globalization;
using System.Text.Json;
using Erp.Localization.Abstractions.Rates;
using Microsoft.Extensions.Options;

namespace Erp.Localization.CO.Rates;

/// <summary>
/// Tasa representativa del mercado desde el servicio de datos abiertos. La fuente publica un valor por periodo (el fin de
/// semana es uno solo); aquí sale uno por día, para que cada día tenga su tasa guardada.
/// <para>
/// Si la fuente falla o contesta algo que no se entiende, lanza: no se guarda nada, se registra el error y se reintenta en la
/// siguiente pasada. Mientras tanto la tasa se carga a mano, y la que carga un usuario nunca la reemplaza la automática.
/// </para>
/// </summary>
internal sealed class OpenDataRateProvider(IHttpClientFactory clients, IOptions<OpenDataRateOptions> options) : IExchangeRateProvider
{
    public const string ProviderCode = "co_trm";
    private const string From = "USD";
    private const string To = "COP";
    private const long MaxResponseBytes = 1024 * 1024;

    public string Code => ProviderCode;

    public async Task<IReadOnlyList<ProvidedRate>> GetRatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var url = settings.Url.Replace("{from}", Day(from), StringComparison.Ordinal).Replace("{to}", Day(to), StringComparison.Ordinal);
        using var client = clients.CreateClient(ProviderCode);
        client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        client.MaxResponseContentBufferSize = MaxResponseBytes;
        using var response = await client.GetAsync(new Uri(url), cancellationToken);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken), from, to, settings);
    }

    internal static IReadOnlyList<ProvidedRate> Parse(byte[] content, DateOnly from, DateOnly to, OpenDataRateOptions settings)
    {
        using var document = JsonDocument.Parse(content);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("La fuente de tasas no contestó una lista.");
        }

        var byDay = new SortedDictionary<DateOnly, decimal>();
        foreach (var row in document.RootElement.EnumerateArray())
        {
            if (!string.IsNullOrEmpty(settings.CurrencyField) && Text(row, settings.CurrencyField) is var currency && currency != To)
            {
                throw new FormatException($"La fuente de tasas contestó en '{currency}' y se esperaba {To}.");
            }

            var rate = decimal.Parse(Text(row, settings.RateField), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            var first = Date(row, settings.ValidFromField, settings);
            var last = Date(row, settings.ValidToField, settings);
            for (var day = first < from ? from : first; day <= last && day <= to; day = day.AddDays(1))
            {
                // Dos valores distintos para el mismo día: no se puede saber cuál rige, y elegir uno sería facturar con él.
                if (!byDay.TryAdd(day, rate) && byDay[day] != rate)
                {
                    throw new FormatException($"La fuente de tasas dio dos valores para el {Day(day)}.");
                }
            }
        }

        return [.. byDay.Select(d => new ProvidedRate(From, To, d.Key, TimeOnly.MinValue, d.Value))];
    }

    private static string Text(JsonElement row, string field)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(field, out var value))
        {
            throw new FormatException($"A la fuente de tasas le falta el campo '{field}'.");
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
    }

    private static DateOnly Date(JsonElement row, string field, OpenDataRateOptions settings) => DateOnly.FromDateTime(
        DateTime.ParseExact(Text(row, field), settings.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None));

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

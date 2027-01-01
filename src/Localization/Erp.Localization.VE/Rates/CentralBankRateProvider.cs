using System.Globalization;
using System.Text.RegularExpressions;
using Erp.Localization.Abstractions.Rates;
using Microsoft.Extensions.Options;

namespace Erp.Localization.VE.Rates;

/// <summary>
/// Tipo de cambio de referencia del banco central, leído de su página: no se encontró un servicio de datos. La página solo muestra la última
/// tasa, con su fecha valor, que suele ser el siguiente día hábil: los días anteriores no se pueden recuperar y se cargan a mano.
/// <para>
/// Si la página no contesta o cambió y ya no se entiende, lanza: no se guarda nada, queda en el log y se reintenta en la siguiente pasada.
/// </para>
/// </summary>
internal sealed partial class CentralBankRateProvider(IHttpClientFactory clients, IOptions<CentralBankRateOptions> options) : IExchangeRateProvider
{
    public const string ProviderCode = "ve_bcv";
    private const string To = "VES";
    private const long MaxResponseBytes = 2 * 1024 * 1024;

    /// <summary>Monedas que se leen y el identificador de su recuadro en la página.</summary>
    private static readonly (string Currency, string Element)[] Boxes = [("USD", "dolar"), ("EUR", "euro")];

    /// <summary>Miles con punto y decimales con coma, como los escribe la página.</summary>
    private static readonly NumberFormatInfo Format = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    public string Code => ProviderCode;

    public async Task<IReadOnlyList<ProvidedRate>> GetRatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var client = clients.CreateClient(ProviderCode);
        client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        client.MaxResponseContentBufferSize = MaxResponseBytes;
        return Parse(await client.GetStringAsync(new Uri(settings.Url), cancellationToken), from, to);
    }

    internal static IReadOnlyList<ProvidedRate> Parse(string page, DateOnly from, DateOnly to)
    {
        // La página trae otras fechas, de los indicadores: solo vale la que sigue a este rótulo.
        var dates = ValueDate().Matches(page);
        if (dates.Count != 1 ||
            !DateOnly.TryParseExact(dates[0].Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new FormatException("No se encontró la fecha valor en la página de la fuente de tasas.");
        }

        var rates = Boxes.Select(b => new ProvidedRate(b.Currency, To, date, TimeOnly.MinValue, Rate(page, b.Currency, b.Element))).ToList();
        return date >= from && date <= to ? rates : [];
    }

    private static decimal Rate(string page, string currency, string element)
    {
        var start = page.IndexOf($"id=\"{element}\"", StringComparison.Ordinal);
        var box = start < 0 ? null : Box().Match(page, start);
        if (box is not { Success: true } || box.Groups["currency"].Value != currency ||
            !decimal.TryParse(box.Groups["rate"].Value, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, Format, out var rate) || rate <= 0)
        {
            throw new FormatException($"No se encontró la tasa de {currency} en la página de la fuente de tasas.");
        }

        return rate;
    }

    [GeneratedRegex("""Fecha Valor:\s*<span[^>]*\scontent="(?<date>\d{4}-\d{2}-\d{2})T""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ValueDate();

    /// <summary>Desde el identificador: la moneda y, antes de que empiece otro recuadro, su valor.</summary>
    [GeneratedRegex(
        """\Gid="\w+"(?:(?!\sid=").)*?<span[^>]*>\s*(?<currency>[A-Z]{3})\s*</span>(?:(?!\sid=").)*?<strong[^>]*>\s*(?<rate>\d{1,3}(?:\.\d{3})*,\d+)\s*</strong>""",
        RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex Box();
}

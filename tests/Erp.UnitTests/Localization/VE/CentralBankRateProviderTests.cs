using System.ComponentModel.DataAnnotations;
using Erp.Localization.Abstractions.Rates;
using Erp.Localization.VE.Rates;

namespace Erp.UnitTests.Localization.VE;

/// <summary>Con la estructura de la página del banco central tal como estaba el 2026-12-31; los valores son inventados.</summary>
public sealed class CentralBankRateProviderTests
{
    private static readonly DateOnly Friday = new(2027, 1, 1);
    private static readonly DateOnly Monday = new(2027, 1, 4);

    [Fact]
    public void Both_currencies_are_read_with_all_their_decimals_on_the_value_date_of_the_page() =>
        Parse(Page()).ShouldBe(
        [
            new ProvidedRate("USD", "VES", Monday, TimeOnly.MinValue, 950.12345678m),
            new ProvidedRate("EUR", "VES", Monday, TimeOnly.MinValue, 1009.5m),
        ]);

    [Fact]
    public void A_value_date_outside_the_requested_days_is_not_returned()
    {
        CentralBankRateProvider.Parse(Page(), Friday, Monday.AddDays(-1)).ShouldBeEmpty();
        CentralBankRateProvider.Parse(Page(), Monday.AddDays(1), Monday.AddDays(5)).ShouldBeEmpty();
    }

    /// <summary>Mejor sin tasa que con una equivocada: con ella se factura.</summary>
    [Theory]
    [InlineData("Fecha Valor:", "Publicado:")]
    [InlineData("2027-01-04T", "04/01/2027 ")]
    [InlineData("2027-01-04T", "2027-13-04T")]
    [InlineData("id=\"euro\"", "id=\"eur\"")]
    [InlineData("> EUR <", "> CNY <")]
    [InlineData(" 1.009,50000000", "")]
    [InlineData("1.009,50000000", "1,009.50000000")]
    [InlineData("1.009,50000000", "0,00000000")]
    [InlineData("1.009,50000000", "N/D")]
    public void A_page_that_is_not_understood_gives_no_rate_at_all(string old, string changed)
    {
        Page().ShouldContain(old);
        Should.Throw<FormatException>(() => Parse(Page().Replace(old, changed, StringComparison.Ordinal)));
    }

    [Fact]
    public void Two_value_dates_are_ambiguous() => Should.Throw<FormatException>(() => Parse(Page() + Page()));

    [Theory]
    [InlineData("http://www.bcv.org.ve/", false)]
    [InlineData("no es una dirección", false)]
    [InlineData("https://tasas.example/", true)]
    public void The_source_must_be_https(string url, bool valid)
    {
        var options = new CentralBankRateOptions { Url = url };

        Validator.TryValidateObject(options, new ValidationContext(options), null, true).ShouldBe(valid);
    }

    private static IReadOnlyList<ProvidedRate> Parse(string page) => CentralBankRateProvider.Parse(page, Friday, Monday);

    private static string Page() => """
        <div id="euro" class="col-sm-12 col-xs-12 ">
          <div class="field-content" ><div class="row recuadrotsmc">
            <div class="col-sm-6 col-xs-6"><img src="/euro.png" class="icono"> <span style="display: inline;"> EUR </span>	 </div>
            <div class="col-sm-6 col-xs-6 centrado textp"><strong class="strong-tb"> 1.009,50000000</strong> </div>
          </div></div>
        </div>
        <div id="yuan" class="col-sm-12 col-xs-12"><span> CNY </span><div><strong class="strong-tb"> 140,10000000 </strong></div></div>
        <div id="dolar" class="col-sm-12 col-xs-12 ">
          <div class="field-content" ><span style="display: inline;"> USD</span>
            <div class="centrado textp" style="font-weight: bold;" > <strong class="strong-tb">950,12345678</strong>  </div></div>
        </div>
        <div class="pull-right dinpro center">
        Fecha Valor: <span  property="dc:date" datatype="xsd:dateTime" content="2027-01-04T00:00:00-04:00" class="date-display-single">Lunes, 04 Enero  2027</span>
        </div>
        <span property="dc:date" datatype="xsd:dateTime" content="2026-11-01T00:00:00-04:00" class="date-display-single">Noviembre - 2026</span>
        """;
}

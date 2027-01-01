using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization;
using static Erp.UnitTests.Localization.Packages.SamplePackages;

namespace Erp.UnitTests.Localization.Packages;

/// <summary>Los datos fiscales de un paquete se revisan al cargarlo: un error no espera a que alguien pida un reporte.</summary>
public sealed class FiscalSeedsTests
{
    [Theory]
    [InlineData("fiscal-calendar.json", """[{ "obligation": "a", "periodStart": "2026-02-01", "periodEnd": "2026-01-01", "dueDates": { "*": "2026-03-01" } }]""")]
    [InlineData("fiscal-calendar.json", """[{ "obligation": "a", "periodStart": "2026-01-01", "periodEnd": "2026-01-31", "dueDates": { "1": "2026-03-01" } }]""")]
    [InlineData("report-formats.json", """[{ "report": "r", "code": "c", "documents": { "sales.invoice": 1 }, "columns": [{ "header": "X", "field": "unknown" }] }]""")]
    [InlineData("report-formats.json", """[{ "report": "r", "code": "c", "documents": { "sales.invoice": 2 }, "columns": [{ "header": "X", "field": "net" }] }]""")]
    [InlineData("retention.json", """[{ "documentType": "sales.invoice", "years": 0, "validFrom": "2020-01-01" }]""")]
    [InlineData("print-fields.json", """[{ "code": "a", "documentTypes": ["sales.invoice"], "place": "company", "source": "companyAttribute" }]""")]
    [InlineData("print-fields.json", """[{ "code": "a", "documentTypes": ["sales.invoice"], "place": "party", "source": "partyContact", "field": "phone" }]""")]
    [InlineData("print-fields.json", """[{ "code": "a", "documentTypes": ["sales.invoice"], "place": "document", "source": "issueTime", "field": "H" }]""")]
    [InlineData("print-fields.json", """[{ "code": "a", "documentTypes": ["sales.invoice"], "place": "document", "source": "issueTime" }]""")]
    [InlineData("print-fields.json", """[{ "code": "a", "documentTypes": ["sales.invoice"], "place": "document", "source": "productCode" }]""")]
    [InlineData("print-fields.json", """[{ "code": "a", "documentTypes": ["sales.invoice"], "place": "line", "source": "text" }]""")]
    public void Wrong_fiscal_data_stops_the_package_from_loading(string file, string content) =>
        Should.Throw<PackageException>(() => Parse(Manifest(), ("Seeds/1.0.0/" + file, content)));

    [Fact]
    public void A_template_can_share_parts_and_a_missing_one_is_an_error()
    {
        var package = Parse(
            Manifest(),
            ("Seeds/1.0.0/templates/sales.invoice.liquid", "<p>{% include \"_total\" %}</p>"),
            ("Seeds/1.0.0/templates/_total.liquid", "{{ document.total }}"));

        package.Data.Templates.ShouldHaveSingleItem().Content.ShouldBe("<p>{{ document.total }}</p>");
        Should.Throw<PackageException>(() =>
            Parse(Manifest(), ("Seeds/1.0.0/templates/sales.invoice.liquid", "{% include \"_nope\" %}")));
    }

    [Fact]
    public void A_template_also_uses_the_newest_part_of_an_earlier_version()
    {
        var package = Parse(
            Manifest(version: "1.3.0"),
            ("Seeds/1.0.0/templates/_total.liquid", "1"),
            ("Seeds/1.1.0/templates/_total.liquid", "2"),
            ("Seeds/1.2.0/templates/sales.invoice.liquid", "<p>{% include \"_total\" %}</p>"),
            ("Seeds/1.3.0/templates/_total.liquid", "3"));

        package.Data.Templates.ShouldHaveSingleItem().Content.ShouldBe("<p>2</p>", "Una versión publicada no cambia por lo que traiga otra posterior.");
    }

    [Fact]
    public void Only_a_withholding_asks_for_a_certificate_and_the_rest_are_stored_as_before()
    {
        Should.Throw<PackageException>(() => Parse(
            Manifest(), ("Seeds/1.0.0/taxes.json", """[{ "code": "vat", "certificate": true, "rates": [] }]""")));

        var package = Parse(Manifest(), ("Seeds/1.0.0/taxes.json",
            """[{ "code": "vat", "rates": [] }, { "code": "wh", "withholding": true, "certificate": true, "rates": [] }]"""));
        package.Data.ToItems().Select(i => i.Data).ShouldBe(["""{"withholding":false}""", """{"withholding":true,"certificate":true}"""]);
    }

    [Theory]
    [InlineData(16, null)]
    [InlineData(15, 15)]
    [InlineData(6, 15)]
    [InlineData(5, 5)]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    [InlineData(-1, null)]
    public void Each_day_belongs_to_the_nearest_notice(int daysLeft, int? stage) => new FiscalCalendarOptions().StageOf(daysLeft).ShouldBe(stage);
}

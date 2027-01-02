using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.Localization.Abstractions.Parties;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>Los formularios de empresa y de terceros dicen cómo se escribe el RIF: sin su letra no es válido.</summary>
public sealed partial class VenezuelanIdentificationTests(ConformanceApi api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_forms_explain_how_to_write_the_number_with_an_example_that_is_accepted()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "ve");
        var validator = api.Api.Services.GetServices<IPartyIdValidator>().Single(v => v.Country == "VE");
        var helps = new List<string>();
        foreach (var language in GoldenFiles.Languages)
        {
            var package = (await GetAsync(company.Client, "/api/v1/organization/options", language)).GetProperty("localizationPackages")
                .EnumerateArray().Single(p => p.GetProperty("code").GetString() == "ve");
            var help = HelpOf(package.GetProperty("taxIdTypes"), "ve_rif").ShouldNotBeNull();
            helps.Add(help);

            var types = (await GetAsync(company.Client, "/api/v1/parties/options", language)).GetProperty("idTypes");
            HelpOf(types, "ve_rif").ShouldBe(help);
            HelpOf(types, "ve_passport").ShouldBeNull("El pasaporte no tiene un formato que explicar.");
            foreach (var code in new[] { "ve_rif", "ve_ci" })
            {
                var example = Example().Match(HelpOf(types, code)!).Value;
                validator.Validate(new PartyIdentification(code, example, null)).IsSuccess.ShouldBeTrue($"{code}: '{example}'");
            }
        }

        helps.ShouldBeUnique("Cada idioma tiene su texto.");
    }

    private static string? HelpOf(JsonElement types, string code) =>
        types.EnumerateArray().Single(t => t.GetProperty("code").GetString() == code).GetProperty("help").GetString();

    private static async Task<JsonElement> GetAsync(HttpClient client, string route, string language)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.Add("Accept-Language", language);
        using var response = await client.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
    }

    [GeneratedRegex(@"[A-Z]-\d+")]
    private static partial Regex Example();
}

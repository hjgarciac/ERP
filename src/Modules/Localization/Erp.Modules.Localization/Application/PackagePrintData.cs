using System.Globalization;
using System.Text.Json;
using Erp.Documents.Fiscal;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Agrega al PDF los campos que el país define para ese documento (<c>print-fields.json</c>), por lugar, y el documento que corrige.
/// Cada campo trae la clave de su rótulo y sus textos: una clave de traducción o el dato tal cual.
/// </summary>
internal sealed class PackagePrintData(
    ILocalizationExtensions extensions, LocalizationRegistry registry, IPartiesApi parties, IOrganizationDirectory organization,
    IssuedDocuments documents) : IDocumentPrintDataSource
{
    private const string LabelPrefix = "localization.print.";
    private const string DateFormat = "yyyy-MM-dd";

    public async Task AddAsync(Document document, IDictionary<string, object?> model, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(document.CompanyId, cancellationToken) is not { Package: not null } company)
        {
            return;
        }

        var data = registry.DataOf(company);
        var fields = data.PrintFields.Where(f => f.DocumentTypes.Contains(document.DocumentType, StringComparer.Ordinal)).ToList();
        var party = fields.Exists(f => f.Source == PrintFieldSource.PartyAttribute) && document is { PartyId: { } partyId, DocumentDate: { } date }
            ? await parties.GetTaxAttributesAsync(partyId, date, cancellationToken)
            : [];
        var series = fields.Exists(f => f.Source == PrintFieldSource.Numbering) && document.SeriesId is { } seriesId
            ? await organization.FindSeriesAsync(seriesId, cancellationToken)
            : null;
        var places = new Dictionary<string, object?>();
        foreach (var place in fields.GroupBy(f => f.Place))
        {
            places[JsonNamingPolicy.CamelCase.ConvertName(place.Key.ToString())] = place
                .OrderBy(f => f.Order).ThenBy(f => f.Code, StringComparer.Ordinal)
                .Select(f => (Field: f, Texts: TextsOf(f, document, company, data, party, series)))
                .Where(f => f.Texts.Count > 0)
                .Select(f => (object?)new Dictionary<string, object?>
                {
                    ["code"] = f.Field.Code,
                    ["label"] = f.Field.Source == PrintFieldSource.Text ? null : LabelPrefix + f.Field.Code,
                    ["texts"] = f.Texts.Select(t => (object?)t).ToList(),
                })
                .ToList();
        }

        model["fields"] = places;
        if (await documents.FindCorrectedAsync(document.Id, cancellationToken) is { } corrected)
        {
            model["reference"] = new Dictionary<string, object?>
            {
                ["type"] = corrected.DocumentType,
                ["number"] = corrected.NumberText,
                ["date"] = corrected.DocumentDate?.ToString(DateFormat, CultureInfo.InvariantCulture),
            };
        }
    }

    private static IReadOnlyList<string> TextsOf(
        PrintFieldSeed field, Document document, CompanyProfile company, PackageData data, IReadOnlyList<PartyTaxAttributeValue> party,
        NumberingSeriesDto? series) => field.Source switch
        {
            PrintFieldSource.Text => [$"{LabelPrefix}{field.Code}.text"],
            PrintFieldSource.CompanyAttribute when document.DocumentDate is { } date => Named(
                data, FiscalAttributeScope.Company, "organization.fiscal_attributes.", field.Field!, company.Fiscal.AttributesOn(field.Field!, date)),
            PrintFieldSource.PartyAttribute => Named(
                data, FiscalAttributeScope.Party, "parties.tax_attributes.", field.Field!, party.Where(a => a.Key == field.Field).Select(a => a.Value)),
            PrintFieldSource.Ext => ReadExt(document.Ext, field.Field!),
            PrintFieldSource.Numbering when series is not null => Numbering(field.Field!, series),
            _ => [],
        };

    /// <summary>Un valor de una lista tiene nombre; uno libre se imprime como está.</summary>
    private static IReadOnlyList<string> Named(
        PackageData data, FiscalAttributeScope scope, string prefix, string attribute, IEnumerable<string> values)
    {
        var options = data.FiscalAttributes.FirstOrDefault(a => a.Scope == scope && a.Code == attribute)?.Options ?? [];
        return [.. values.Select(v => options.Contains(v, StringComparer.Ordinal) ? $"{prefix}{attribute}.options.{v}" : v)];
    }

    private static IReadOnlyList<string> ReadExt(string ext, string field)
    {
        using var json = JsonDocument.Parse(ext);
        return json.RootElement.TryGetProperty(field, out var value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? [value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText()]
            : [];
    }

    private static IReadOnlyList<string> Numbering(string field, NumberingSeriesDto series) => field switch
    {
        NumberingFields.Prefix when series.Prefix.Length > 0 => [series.Prefix],
        NumberingFields.Range => [FormattableString.Invariant($"{series.Prefix}{series.RangeFrom} – {(series.RangeTo is { } to ? $"{series.Prefix}{to}" : "…")}")],
        NumberingFields.ValidFrom => [series.ValidFrom.ToString(DateFormat, CultureInfo.InvariantCulture)],
        NumberingFields.ValidTo when series.ValidTo is { } last => [last.ToString(DateFormat, CultureInfo.InvariantCulture)],
        _ => [],
    };
}

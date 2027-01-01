using System.Globalization;
using System.Text.Json;
using Erp.Documents.Fiscal;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Agrega al PDF los campos que el país define para ese documento (<c>print-fields.json</c>), por lugar, y el documento que corrige.
/// Cada campo trae la clave de su rótulo y sus textos: una clave de traducción o el dato tal cual.
/// </summary>
internal sealed class PackagePrintData(
    ILocalizationExtensions extensions, LocalizationRegistry registry, IPartiesApi parties, IOrganizationDirectory organization,
    IssuedDocuments documents, ICatalogProductsApi products, IFiscalStore store) : IDocumentPrintDataSource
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
        var found = new Found(party, series, await ReadContactAsync(fields, document, cancellationToken), await ReadIssueTimeAsync(fields, document, cancellationToken));
        if (fields.Exists(f => f.Source == PrintFieldSource.ProductCode))
        {
            await AddProductCodesAsync(document, model, cancellationToken);
        }

        var places = new Dictionary<string, object?>();
        foreach (var place in fields.Where(f => f.Source != PrintFieldSource.ProductCode).GroupBy(f => f.Place))
        {
            places[JsonNamingPolicy.CamelCase.ConvertName(place.Key.ToString())] = place
                .OrderBy(f => f.Order).ThenBy(f => f.Code, StringComparer.Ordinal)
                .Select(f => (Field: f, Texts: TextsOf(f, document, company, data, found)))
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
                ["total"] = corrected.Total,
                ["currency"] = corrected.CurrencyCode,
                ["control_number"] = corrected.FiscalStatus == DocumentStates.FiscalNone
                    ? null
                    : (await store.FindControlNumbersAsync([corrected.Id], cancellationToken)).GetValueOrDefault(corrected.Id),
            };
        }
    }

    /// <summary>Lo que solo se lee si algún campo lo pide.</summary>
    /// <param name="Contact">Datos de contacto del tercero, por <see cref="PartyContactFields"/>.</param>
    /// <param name="IssuedAt">En la zona horaria de la sucursal.</param>
    private sealed record Found(
        IReadOnlyList<PartyTaxAttributeValue> Party, NumberingSeriesDto? Series, IReadOnlyDictionary<string, string> Contact, DateTime? IssuedAt);

    private async Task<IReadOnlyDictionary<string, string>> ReadContactAsync(
        List<PrintFieldSeed> fields, Document document, CancellationToken cancellationToken)
    {
        var contact = new Dictionary<string, string>(StringComparer.Ordinal);
        if (document.PartyId is not { } party)
        {
            return contact;
        }

        foreach (var field in fields.Where(f => f.Source == PrintFieldSource.PartyContact).Select(f => f.Field!).Distinct(StringComparer.Ordinal))
        {
            var text = field == PartyContactFields.Address
                ? await parties.FindDocumentAddressAsync(party, cancellationToken)
                : await parties.FindDocumentEmailAsync(party, cancellationToken);
            if (!string.IsNullOrEmpty(text))
            {
                contact[field] = text;
            }
        }

        return contact;
    }

    private async Task<DateTime?> ReadIssueTimeAsync(List<PrintFieldSeed> fields, Document document, CancellationToken cancellationToken) =>
        fields.Exists(f => f.Source == PrintFieldSource.IssueTime) && document.IssuedAt is { } issued
            ? await organization.FindLocalTimeAsync(document.BranchId, issued, cancellationToken)
            : null;

    /// <summary>Agrega a cada línea, como <c>code</c>, el código de su producto.</summary>
    private async Task AddProductCodesAsync(Document document, IDictionary<string, object?> model, CancellationToken cancellationToken)
    {
        var ids = document.Lines.Where(l => l.ProductId is not null).ToDictionary(l => l.LineNumber, l => l.ProductId!.Value);
        if (ids.Count == 0 || model["lines"] is not IEnumerable<object?> lines)
        {
            return;
        }

        var known = await products.FindManyAsync([.. ids.Values.Distinct()], cancellationToken);
        foreach (var line in lines.OfType<IDictionary<string, object?>>())
        {
            line["code"] = line["number"] is int number && ids.TryGetValue(number, out var id) && known.TryGetValue(id, out var product) ? product.Sku : null;
        }
    }

    private static IReadOnlyList<string> TextsOf(
        PrintFieldSeed field, Document document, CompanyProfile company, PackageData data, Found found) => field.Source switch
        {
            PrintFieldSource.Text => [$"{LabelPrefix}{field.Code}.text"],
            PrintFieldSource.CompanyAttribute when document.DocumentDate is { } date => Named(
                data, FiscalAttributeScope.Company, "organization.fiscal_attributes.", field.Field!, company.Fiscal.AttributesOn(field.Field!, date)),
            PrintFieldSource.PartyAttribute => Named(
                data, FiscalAttributeScope.Party, "parties.tax_attributes.", field.Field!, found.Party.Where(a => a.Key == field.Field).Select(a => a.Value)),
            PrintFieldSource.Ext => ReadExt(document.Ext, field.Field!),
            PrintFieldSource.Numbering when found.Series is { } series => Numbering(field.Field!, series),
            PrintFieldSource.PartyContact when found.Contact.TryGetValue(field.Field!, out var contact) => [contact],
            PrintFieldSource.IssueTime when found.IssuedAt is { } issued => [issued.ToString(field.Field, CultureInfo.InvariantCulture)],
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

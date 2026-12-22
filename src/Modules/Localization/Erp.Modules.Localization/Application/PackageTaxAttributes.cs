using System.Text.Json;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Parties.Contracts;
using Erp.Rules;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Da a las reglas de impuestos los atributos del tercero y de la empresa que el paquete declara para ellas. Un dato que falta
/// queda ausente: las reglas deciden qué hacer sin él.
/// </summary>
internal sealed class PackageTaxAttributes(LocalizationRegistry registry, IPartiesApi parties) : ITaxAttributeSource
{
    public async Task AddAttributesAsync(TaxRequest request, IDictionary<string, RuleValue> attributes, CancellationToken cancellationToken)
    {
        if (request.Company is not { Package: { } active } company)
        {
            return;
        }

        var inputs = (registry.Find(active.Code)?.DataAt(active.Version).FiscalAttributes ?? []).Where(a => a.TaxInput is not null).ToList();
        if (inputs.Find(a => a.Scope == FiscalAttributeScope.Company) is { } own)
        {
            using var fields = JsonDocument.Parse(company.Fiscal.Ext);
            if (fields.RootElement.TryGetProperty(own.Code, out var value) && value.GetString() is { } text)
            {
                attributes[own.TaxInput!] = RuleValue.From(text);
            }
        }

        if (inputs.Find(a => a.Scope == FiscalAttributeScope.Party) is { } theirs && request.Document.PartyId is { } partyId &&
            (await parties.GetTaxAttributesAsync(partyId, request.Date, cancellationToken)).FirstOrDefault(a => a.Key == theirs.Code) is { } found)
        {
            attributes[theirs.TaxInput!] = RuleValue.From(found.Value);
        }
    }
}

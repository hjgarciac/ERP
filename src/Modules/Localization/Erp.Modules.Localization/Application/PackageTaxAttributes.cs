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
        foreach (var own in inputs.Where(a => a.Scope == FiscalAttributeScope.Company))
        {
            if (company.Fiscal.AttributeOn(own.Code, request.Date) is { } value)
            {
                attributes[own.TaxInput!] = RuleValue.From(value);
            }
        }

        var theirs = inputs.Where(a => a.Scope == FiscalAttributeScope.Party).ToDictionary(a => a.Code, a => a.TaxInput!, StringComparer.Ordinal);
        if (theirs.Count == 0 || request.Document.PartyId is not { } partyId)
        {
            return;
        }

        foreach (var found in await parties.GetTaxAttributesAsync(partyId, request.Date, cancellationToken))
        {
            if (theirs.TryGetValue(found.Key, out var input))
            {
                attributes[input] = RuleValue.From(found.Value);
            }
        }
    }
}

using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Application;

/// <summary>Tipos de identificación de todos los validadores registrados.</summary>
internal sealed class PartyIdCatalog
{
    private readonly Dictionary<string, (PartyIdType Type, IPartyIdValidator Validator)> _byCode = new(StringComparer.Ordinal);

    public PartyIdCatalog(IEnumerable<IPartyIdValidator> validators, TranslationCatalog translations)
    {
        foreach (var validator in validators)
        {
            foreach (var type in validator.Types)
            {
                if (type.Code.Length > Party.IdTypeMaxLength || !_byCode.TryAdd(type.Code, (type, validator)))
                {
                    throw new InvalidOperationException(
                        $"El tipo de identificación '{type.Code}' es demasiado largo o está declarado más de una vez.");
                }

                TranslatedCatalog.Require(translations, type.NameKey);
            }
        }
    }

    /// <summary>Los que se ofrecen a un tenant.</summary>
    public IEnumerable<(PartyIdType Type, string? Country)> Of(OfferedCountries countries) =>
        _byCode.Values.Where(t => countries.Include(t.Validator.Country)).Select(t => (t.Type, t.Validator.Country));

    /// <summary>País de un tipo; <c>null</c> si no es de ninguno o no existe.</summary>
    public string? CountryOf(string? type) => type is not null && _byCode.TryGetValue(type, out var entry) ? entry.Validator.Country : null;

    /// <summary>La identificación en su forma canónica, según el validador de su tipo.</summary>
    public Result<PartyIdentification> Validate(PartyKind kind, string? type, string? number, string? checkDigit)
    {
        if (type is null || !_byCode.TryGetValue(type, out var entry) || !entry.Type.Kinds.Contains(kind))
        {
            return Result.Failure<PartyIdentification>(PartyErrors.IdTypeInvalid);
        }

        if (PartyText.EmptyToNull(number) is not { } text)
        {
            return Result.Failure<PartyIdentification>(PartyErrors.IdNumberInvalid);
        }

        var digit = PartyText.EmptyToNull(checkDigit)?.ToUpperInvariant();
        if (digit is not null && !entry.Type.HasCheckDigit)
        {
            return Result.Failure<PartyIdentification>(PartyErrors.CheckDigitInvalid);
        }

        var result = entry.Validator.Validate(new PartyIdentification(type, text, digit));
        if (result.IsFailure)
        {
            return result;
        }

        // Lo que el tipo declara se cumple aunque su validador lo olvide: el formulario confía en ello.
        if (entry.Type.DigitsOnly && !result.Value.Number.All(char.IsAsciiDigit))
        {
            return Result.Failure<PartyIdentification>(PartyErrors.IdNumberInvalid);
        }

        if (entry.Type.DigitsOnly && result.Value.CheckDigit is { } computed && !computed.All(char.IsAsciiDigit))
        {
            return Result.Failure<PartyIdentification>(PartyErrors.CheckDigitInvalid);
        }

        return !PartyText.Fits(result.Value.Number, Party.IdNumberMaxLength) ? Result.Failure<PartyIdentification>(PartyErrors.IdNumberInvalid)
            : !PartyText.Fits(result.Value.CheckDigit, Party.CheckDigitMaxLength) ? Result.Failure<PartyIdentification>(PartyErrors.CheckDigitInvalid)
            : result;
    }
}

/// <summary>Atributos fiscales de todos los paquetes de país instalados.</summary>
internal sealed class PartyTaxAttributeCatalog
{
    private readonly Dictionary<string, PartyTaxAttributeDefinition> _byKey = new(StringComparer.Ordinal);

    public PartyTaxAttributeCatalog(IEnumerable<PartyTaxAttributeDefinition> definitions, TranslationCatalog translations)
    {
        foreach (var definition in definitions)
        {
            if (!_byKey.TryAdd(definition.Key, definition))
            {
                throw new InvalidOperationException($"El atributo fiscal '{definition.Key}' está declarado más de una vez.");
            }

            TranslatedCatalog.Require(translations, definition.NameKey);
            foreach (var option in definition.Options)
            {
                TranslatedCatalog.Require(translations, definition.OptionNameKey(option));
            }
        }
    }

    /// <summary>Los que se ofrecen a un tenant.</summary>
    public IEnumerable<PartyTaxAttributeDefinition> Of(OfferedCountries countries) => _byKey.Values.Where(a => countries.Include(a.Country));

    /// <summary>Los que declaran en sus semillas los paquetes instalados, en cualquiera de sus versiones.</summary>
    public static IEnumerable<PartyTaxAttributeDefinition> FromPackages(LocalizationRegistry registry) =>
        registry.Packages.SelectMany(p => p.Data.FiscalAttributes
            .Where(a => a.Scope == FiscalAttributeScope.Party)
            .Select(a => new PartyTaxAttributeDefinition(a.Code, [.. a.Options ?? []]) { Multiple = a.Multiple, Country = p.Manifest.Country }));

    /// <summary>El atributo admite varios valores a la vez. El de un paquete que ya no está instalado, no.</summary>
    public bool AllowsSeveral(string key) => _byKey.TryGetValue(key, out var definition) && definition.Multiple;

    /// <summary>El valor sin espacios en los extremos, si la clave se ofrece al tenant y lo admite.</summary>
    public Result<string> Validate(string? key, string? value, OfferedCountries countries)
    {
        if (key is null || !_byKey.TryGetValue(key, out var definition) || !countries.Include(definition.Country))
        {
            return Result.Failure<string>(PartyErrors.TaxAttributeKeyUnknown);
        }

        return PartyText.EmptyToNull(value) is { } text && PartyText.Fits(text, PartyTaxEntry.ValueMaxLength) &&
               (definition.Options.Count == 0 || definition.Options.Contains(text, StringComparer.Ordinal))
            ? Result.Success(text)
            : Result.Failure<string>(PartyErrors.TaxAttributeValueInvalid);
    }
}

internal static class TranslatedCatalog
{
    /// <summary>Un paquete sin los textos de lo que declara es un error de quien lo instala, no algo que deba ver el usuario.</summary>
    public static void Require(TranslationCatalog translations, string key)
    {
        if (translations.Find(TranslationCatalog.DefaultLanguage, key) is null)
        {
            throw new InvalidOperationException($"Falta la traducción '{key}'.");
        }
    }
}

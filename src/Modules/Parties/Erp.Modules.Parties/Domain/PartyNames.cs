using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Parties.Contracts;

namespace Erp.Modules.Parties.Domain;

/// <summary>Nombres estables de los enumerados en la base y la API.</summary>
internal static class PartyNames
{
    public static string Of(PartyKind kind) => kind == PartyKind.Person ? "person" : "organization";

    public static PartyKind? ToKind(string? name) => name switch
    {
        "person" => PartyKind.Person,
        "organization" => PartyKind.Organization,
        _ => null,
    };

    public static PartyKind ReadKind(string name) =>
        ToKind(name) ?? throw new InvalidOperationException($"Tipo de persona desconocido: '{name}'.");
}

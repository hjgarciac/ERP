namespace Erp.Modules.Parties;

public sealed class PartiesOptions
{
    public const string SectionName = "Parties";

    /// <summary>Atributos fiscales de ejemplo, para probar la ficha sin ningún paquete de país. Solo en Development.</summary>
    public bool SampleTaxAttributes { get; init; }
}

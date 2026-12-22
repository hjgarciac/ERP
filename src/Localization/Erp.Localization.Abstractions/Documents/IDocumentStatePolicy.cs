namespace Erp.Localization.Abstractions.Documents;

/// <summary>Cambio de estado fiscal permitido.</summary>
/// <param name="Code">Acción (p. ej. <c>transmit</c>).</param>
/// <param name="From">Estados desde los que se puede hacer.</param>
/// <param name="To">Estado al que lleva.</param>
/// <param name="RequiresReason">Exige un motivo, que queda en el documento.</param>
public sealed record FiscalTransition(string Code, IReadOnlyList<string> From, string To, bool RequiresReason = false);

/// <summary>
/// Estados fiscales de un tipo de documento. Todos empiezan en <see cref="Initial"/>; el ciclo de vida (borrador, emitido,
/// anulado) es del núcleo y un paquete no lo cambia.
/// </summary>
/// <param name="States">Los que se agregan a <see cref="Initial"/>.</param>
/// <param name="Transitions">Cambios permitidos.</param>
/// <param name="OnIssue">Transición que se aplica sola al emitir; <c>null</c> = ninguna.</param>
public sealed record FiscalStateModel(IReadOnlyList<string> States, IReadOnlyList<FiscalTransition> Transitions, string? OnIssue)
{
    /// <summary>El documento no ha tenido que ver con ningún organismo fiscal.</summary>
    public const string Initial = "none";
}

/// <summary>Estados fiscales extra y sus transiciones. Pura: se consulta una vez al arrancar.</summary>
public interface IDocumentStatePolicy
{
    /// <param name="documentType">Tipo del núcleo (<c>modulo.tipo</c>).</param>
    /// <returns><c>null</c> si ese tipo no tiene estados fiscales.</returns>
    FiscalStateModel? For(string documentType);
}

internal sealed class NoFiscalStates : IDocumentStatePolicy
{
    public FiscalStateModel? For(string documentType) => null;
}

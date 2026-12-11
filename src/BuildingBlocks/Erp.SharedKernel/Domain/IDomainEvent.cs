namespace Erp.SharedKernel.Domain;

/// <summary>Hecho ocurrido dentro de un agregado. Se despacha dentro del mismo proceso/transacción.</summary>
public interface IDomainEvent
{
    DateTimeOffset OccurredAtUtc { get; }
}

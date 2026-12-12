namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Declara que una migración rompe a propósito la compatibilidad con la versión anterior (fase <i>contract</i>): borra,
/// renombra o restringe algo que ninguna versión desplegada usa ya. Sin él, las pruebas de arquitectura rechazan esas
/// operaciones, porque la versión anterior sigue atendiendo mientras se migra.
/// </summary>
/// <param name="reason">Desde qué versión dejó de usarse.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ContractMigrationAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}

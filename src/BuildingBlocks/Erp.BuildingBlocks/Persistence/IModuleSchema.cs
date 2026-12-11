namespace Erp.BuildingBlocks.Persistence;

/// <summary>Declara el esquema de BD de un DbContext de módulo, conocido sin instanciarlo.</summary>
public interface IModuleSchema
{
    static abstract string SchemaName { get; }
}

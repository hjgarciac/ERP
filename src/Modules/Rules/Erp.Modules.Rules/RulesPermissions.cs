namespace Erp.Modules.Rules;

/// <summary>Permisos del módulo. Publicar va aparte de editar: es lo que cambia cómo se calculan los documentos.</summary>
public static class RulesPermissions
{
    /// <summary>Consultar conjuntos y unidades de valor, y simular.</summary>
    public const string SetsRead = "rules.sets.read";

    /// <summary>Crear y editar borradores y unidades de valor.</summary>
    public const string SetsManage = "rules.sets.manage";

    public const string SetsPublish = "rules.sets.publish";
}

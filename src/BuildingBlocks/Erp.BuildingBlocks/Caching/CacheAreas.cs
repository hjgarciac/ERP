namespace Erp.BuildingBlocks.Caching;

/// <summary>Áreas de <see cref="ITenantCache"/> de las que dependen otras: quien las cambia y quien depende de ellas comparten el nombre.</summary>
public static class CacheAreas
{
    /// <summary>Permisos efectivos de los usuarios.</summary>
    public const string Access = "access";

    /// <summary>Derechos del plan.</summary>
    public const string Entitlements = "entitlements";

    /// <summary>Flags: las decisiones de un tenant o, en <see cref="Everyone"/>, los porcentajes generales.</summary>
    public const string Flags = "flags";

    /// <summary>Menú de cada usuario.</summary>
    public const string Menu = "menu";

    /// <summary>Datos que no son de ningún tenant.</summary>
    public static readonly Guid Everyone = Guid.Empty;
}

/// <summary>Área de la que depende una entrada: al invalidarla, la entrada deja de valer.</summary>
public sealed record CacheDependency(Guid TenantId, string Area);

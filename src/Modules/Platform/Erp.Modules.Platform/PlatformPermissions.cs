using Erp.BuildingBlocks.FeatureFlags;

namespace Erp.Modules.Platform;

/// <summary>Permisos de la plataforma dentro de un tenant. La consola del operador no usa permisos, sino su rol.</summary>
public static class PlatformPermissions
{
    public const string ParametersRead = "platform.parameters.read";
    public const string ParametersManage = "platform.parameters.manage";
    public const string UsageRead = "platform.usage.read";
    public const string MenuManage = "platform.menu.manage";
}

/// <summary>Flags que declara la plataforma.</summary>
public static class PlatformFlags
{
    /// <summary>El administrador del tenant ve su plan y su consumo.</summary>
    public static readonly FeatureFlagDefinition TenantUsage = new("platform.tenant_usage", "flags.platform.tenant_usage");
}

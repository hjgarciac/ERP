using Erp.BuildingBlocks.Parameters;

namespace Erp.Modules.Platform;

/// <summary>Parámetros que declara la plataforma.</summary>
public static class PlatformParameters
{
    /// <summary>Con qué porcentaje de lo incluido en el plan se avisa del consumo del mes.</summary>
    public static readonly Parameter<int> UsageAlertPercentage =
        ParameterDefinition.WholeNumber("platform.usage.alert_percentage", 100, ParameterLevel.Tenant, minimum: 50, maximum: 100);
}

using Microsoft.AspNetCore.Builder;

namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Endpoint que puede usar un usuario autenticado SIN tenant (operaciones de plataforma). Obliga a dejar el motivo
/// escrito; el endpoint debe exigir su propia política (p. ej. superadmin de plataforma).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowWithoutTenantAttribute : Attribute
{
    public AllowWithoutTenantAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    public string Reason { get; }
}

public static class AllowWithoutTenantExtensions
{
    public static TBuilder AllowWithoutTenant<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new AllowWithoutTenantAttribute(reason));
}

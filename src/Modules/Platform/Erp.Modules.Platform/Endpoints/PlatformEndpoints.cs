using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Tenants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Platform.Endpoints;

internal static class PlatformEndpoints
{
    public const string RoutePrefix = "/api/v1/platform";
    public const string TestTenantsRoute = RoutePrefix + "/test-tenants";

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<IOptions<PlatformOptions>>().Value;
        var group = endpoints.MapGroup(RoutePrefix).WithTags("Platform");

        // Solo si se habilita por configuración (desarrollo/pruebas); si no, la ruta no existe (404).
        if (options.TestTenants.Enabled)
        {
            group.MapPost("/test-tenants", CreateTestTenantAsync)
                .RequireAuthorization(PlatformPolicies.SuperAdmin)
                .AllowWithoutPermission("Operación de plataforma: exige el rol superadmin, no permisos de un tenant.")
                .AllowWithoutTenant("El operador de plataforma no actúa dentro de un tenant.")
                .RequireIdempotency<CreateTestTenantRequest>()
                .WithName("CreateTestTenant");
        }

        return endpoints.MapPlatformConsoleEndpoints().MapTenantSettingsEndpoints().MapMenuEndpoints();
    }

    private static async Task<IResult> CreateTestTenantAsync(
        CreateTestTenantRequest request,
        TestTenantProvisioner provisioner,
        IOptions<PlatformOptions> options,
        CancellationToken cancellationToken)
    {
        var admin = request.Admin is null
            ? null
            : new TenantAdminUser(request.Admin.Email ?? "", request.Admin.FirstName ?? "", request.Admin.LastName ?? "");
        var command = new CreateTestTenantCommand(
            request.Name ?? string.Empty,
            request.PlanId ?? Guid.Empty,
            string.IsNullOrWhiteSpace(request.ShardKey) ? options.Value.TestTenants.DefaultShardKey : request.ShardKey,
            request.Region ?? string.Empty,
            admin);

        var result = await provisioner.CreateAsync(command, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        var created = result.Value;
        return Results.Json(
            new CreateTestTenantResponse(created.TenantId, created.AdminUserId, created.AdminEmail),
            statusCode: StatusCodes.Status201Created);
    }
}

/// <summary>Body de <c>POST /api/v1/platform/test-tenants</c>. El id del tenant lo genera el servidor.</summary>
public sealed record CreateTestTenantRequest(string? Name, Guid? PlanId, string? ShardKey, string? Region, TenantAdminRequest? Admin);

public sealed record TenantAdminRequest(string? Email, string? FirstName, string? LastName);

/// <param name="AdminUserId">Ficha del administrador, que recibe por correo el enlace para definir su contraseña.</param>
public sealed record CreateTestTenantResponse(Guid TenantId, Guid AdminUserId, string AdminEmail);

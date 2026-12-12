using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Identity;

/// <summary>Roles y asignaciones a través de la API.</summary>
internal static class AccessTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<RoleResponse> CreateRoleAsync(
        HttpClient client, string name, string[] permissions, params RoleLimitDto[] limits)
    {
        using var response = await SendAsync(client, "POST", RoleEndpoints.RolesRoute, new { name, permissions, limits });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;
    }

    public static async Task<UserRoleResponse> AssignAsync(
        HttpClient client, Guid userId, Guid roleId, string? scopeKind = null, Guid? scopeId = null)
    {
        using var response = await SendAsync(
            client, "POST", $"{IdentityEndpoints.UsersRoute}/{userId}/roles", new { roleId, scopeKind, scopeId });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<UserRoleResponse>(Ct))!;
    }

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string route, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        if (method is "POST" or "PUT")
        {
            request.Content = JsonContent.Create(body ?? new { });
        }

        return await client.SendAsync(request, Ct);
    }

    public static async Task ShouldFailAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            response.StatusCode.ShouldBe(status, text);
            using var problem = JsonDocument.Parse(text);
            problem.RootElement.GetProperty("code").GetString().ShouldBe(code);
        }
    }

    public static async Task SynchronizeAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<IPermissionCatalogSync>().SynchronizeAsync(Ct)).ShouldBeEmpty();
    }
}

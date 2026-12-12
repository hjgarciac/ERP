using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Identity.Application.Security;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.Modules.Identity.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Identity.Endpoints;

internal static class IdentityEndpoints
{
    public const string UsersRoute = "/api/v1/identity/users";
    public const string PolicyRoute = "/api/v1/identity/security-policy";
    public const string MeRoute = "/api/v1/me";

    private const string OwnData = "Cada usuario administra su propio perfil y sus propias sesiones.";

    private static readonly Error SortInvalid =
        Error.Validation("identity.user.sort_invalid", "Orden no admitido: displayName, email (con '-' para descendente).");

    private static readonly Error StatusInvalid =
        Error.Validation("identity.user.status_invalid", "Estado no admitido: invited, active, blocked.");

    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var users = endpoints.MapGroup(UsersRoute).WithTags("Users");
        users.MapGet("/", ListUsersAsync).RequirePermission(IdentityPermissions.UsersRead).WithName("ListUsers");
        users.MapPost("/", InviteUserAsync)
            .RequirePermission(IdentityPermissions.UsersInvite)
            .RequireIdempotency<InviteUserRequest>()
            .WithValidation<InviteUserRequest>()
            .WithName("InviteUser");
        users.MapGet("/{userId:guid}", GetUserAsync).RequirePermission(IdentityPermissions.UsersRead).WithName("GetUser");
        users.MapPost("/{userId:guid}/block", BlockUserAsync)
            .RequirePermission(IdentityPermissions.UsersManage).RequireIdempotency<NoBody>().WithName("BlockUser");
        users.MapPost("/{userId:guid}/activate", ActivateUserAsync)
            .RequirePermission(IdentityPermissions.UsersManage).RequireIdempotency<NoBody>().WithName("ActivateUser");
        users.MapPost("/{userId:guid}/invitation", ResendInvitationAsync)
            .RequirePermission(IdentityPermissions.UsersInvite).RequireIdempotency<NoBody>().WithName("ResendUserInvitation");
        users.MapGet("/{userId:guid}/sessions", ListSessionsAsync)
            .RequirePermission(IdentityPermissions.SessionsRead).WithName("ListUserSessions");
        // Cerrar una sesión dos veces da igual: si el proveedor de identidad falla, el reintento debe volver a intentarlo.
        users.MapDelete("/{userId:guid}/sessions", RevokeSessionsAsync)
            .RequirePermission(IdentityPermissions.SessionsRevoke).RequireIdempotency<NoBody>(retryExternalFailures: true).WithName("RevokeUserSessions");
        users.MapDelete("/{userId:guid}/sessions/{sessionId}", RevokeSessionAsync)
            .RequirePermission(IdentityPermissions.SessionsRevoke).RequireIdempotency<NoBody>(retryExternalFailures: true).WithName("RevokeUserSession");

        var policy = endpoints.MapGroup(PolicyRoute).WithTags("Security policy");
        policy.MapGet("/", GetPolicyAsync).RequirePermission(IdentityPermissions.PolicyRead).WithName("GetSecurityPolicy");
        policy.MapPut("/", UpdatePolicyAsync)
            .RequirePermission(IdentityPermissions.PolicyManage)
            .RequireIdempotency<UpdateSecurityPolicyRequest>()
            .WithValidation<UpdateSecurityPolicyRequest>()
            .WithName("UpdateSecurityPolicy");

        var me = endpoints.MapGroup(MeRoute).WithTags("Me").AllowWithoutPermission(OwnData);
        me.MapPut("/profile", UpdateProfileAsync)
            .RequireIdempotency<UpdateProfileRequest>()
            .WithValidation<UpdateProfileRequest>()
            .WithName("UpdateMyProfile");
        me.MapGet("/sessions", ListMySessionsAsync).WithName("ListMySessions");
        me.MapDelete("/sessions", RevokeMyOtherSessionsAsync)
            .RequireIdempotency<NoBody>(retryExternalFailures: true).WithName("RevokeMyOtherSessions");
        me.MapDelete("/sessions/{sessionId}", RevokeMySessionAsync)
            .RequireIdempotency<NoBody>(retryExternalFailures: true).WithName("RevokeMySession");
        return endpoints;
    }

    private static async Task<Results<Ok<CursorPage<UserResponse>>, ProblemHttpResult>> ListUsersAsync(
        string? search,
        string? status,
        string? sort,
        [AsParameters] PageRequest page,
        UserQueries queries,
        CancellationToken cancellationToken)
    {
        if (sort is not null && !UserQueries.IsValidSort(sort))
        {
            return SortInvalid.ToTypedProblem();
        }

        var parsed = UserStatusNames.TryParse(status);
        if (!string.IsNullOrEmpty(status) && parsed is null)
        {
            return StatusInvalid.ToTypedProblem();
        }

        var users = await queries.ListAsync(search, parsed, sort, page, cancellationToken);
        return TypedResults.Ok(users.Map(UserResponse.From));
    }

    private static async Task<Results<Created<UserResponse>, ProblemHttpResult>> InviteUserAsync(
        InviteUserRequest request, UserAdministration administration, CancellationToken cancellationToken)
    {
        var result = await administration.InviteAsync(
            new InviteUserCommand(
                request.Email, request.FirstName, request.LastName, request.Language, request.TimeZone, request.IsAdministrator),
            cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{UsersRoute}/{result.Value.Id}", UserResponse.From(result.Value))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<UserResponse>, ProblemHttpResult>> GetUserAsync(
        Guid userId, IUserRepository users, CancellationToken cancellationToken) =>
        await users.FindAsync(userId, cancellationToken) is { } user
            ? TypedResults.Ok(UserResponse.From(user))
            : UserErrors.NotFound.ToTypedProblem();

    private static async Task<Results<Ok<UserResponse>, ProblemHttpResult>> BlockUserAsync(
        Guid userId, UserAdministration administration, CancellationToken cancellationToken) =>
        ToResponse(await administration.BlockAsync(userId, cancellationToken));

    private static async Task<Results<Ok<UserResponse>, ProblemHttpResult>> ActivateUserAsync(
        Guid userId, UserAdministration administration, CancellationToken cancellationToken) =>
        ToResponse(await administration.ActivateAsync(userId, cancellationToken));

    private static async Task<Results<Ok<UserResponse>, ProblemHttpResult>> ResendInvitationAsync(
        Guid userId, UserAdministration administration, CancellationToken cancellationToken) =>
        ToResponse(await administration.ResendInvitationAsync(userId, cancellationToken));

    private static Task<Results<Ok<SessionListResponse>, ProblemHttpResult>> ListSessionsAsync(
        Guid userId, UserSessions sessions, IUserContext current, CancellationToken cancellationToken) =>
        ListSessionsOfAsync(userId, sessions, current, cancellationToken);

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeSessionsAsync(
        Guid userId, UserSessions sessions, CancellationToken cancellationToken) =>
        ToNoContent(await sessions.RevokeAllAsync(userId, cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeSessionAsync(
        Guid userId, string sessionId, UserSessions sessions, CancellationToken cancellationToken) =>
        ToNoContent(await sessions.RevokeAsync(userId, sessionId, cancellationToken));

    private static async Task<Ok<SecurityPolicyResponse>> GetPolicyAsync(SecurityPolicies policies, CancellationToken cancellationToken) =>
        TypedResults.Ok(new SecurityPolicyResponse((await policies.GetAsync(cancellationToken)).MfaRequired));

    private static async Task<Ok<SecurityPolicyResponse>> UpdatePolicyAsync(
        UpdateSecurityPolicyRequest request, SecurityPolicies policies, CancellationToken cancellationToken) =>
        TypedResults.Ok(new SecurityPolicyResponse(
            (await policies.RequireMfaAsync(request.MfaRequired!.Value, cancellationToken)).MfaRequired));

    private static async Task<Results<Ok<UserResponse>, ProblemHttpResult>> UpdateProfileAsync(
        UpdateProfileRequest request, UserProfile profile, CancellationToken cancellationToken) =>
        ToResponse(await profile.ChangePreferencesAsync(request.Language, request.TimeZone, cancellationToken));

    private static Task<Results<Ok<SessionListResponse>, ProblemHttpResult>> ListMySessionsAsync(
        UserSessions sessions, IUserContext current, CancellationToken cancellationToken) =>
        ListSessionsOfAsync(MyId(current), sessions, current, cancellationToken);

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeMyOtherSessionsAsync(
        UserSessions sessions, IUserContext current, CancellationToken cancellationToken) =>
        ToNoContent(await sessions.RevokeAllAsync(MyId(current), cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeMySessionAsync(
        string sessionId, UserSessions sessions, IUserContext current, CancellationToken cancellationToken) =>
        ToNoContent(await sessions.RevokeAsync(MyId(current), sessionId, cancellationToken));

    private static async Task<Results<Ok<SessionListResponse>, ProblemHttpResult>> ListSessionsOfAsync(
        Guid userId, UserSessions sessions, IUserContext current, CancellationToken cancellationToken)
    {
        var result = await sessions.ListAsync(userId, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(new SessionListResponse(
                [.. result.Value.Select(s => new SessionResponse(s.Id, s.IpAddress, s.StartedAt, s.LastAccessAt, s.Id == current.SessionId))]))
            : result.Error.ToTypedProblem();
    }

    /// <summary>El middleware de acceso garantiza la ficha en toda petición con tenant.</summary>
    private static Guid MyId(IUserContext current) =>
        current.User?.Id ?? throw new InvalidOperationException("La petición no tiene usuario del tenant.");

    private static Results<Ok<UserResponse>, ProblemHttpResult> ToResponse(Result<AppUser> result) =>
        result.IsSuccess ? TypedResults.Ok(UserResponse.From(result.Value)) : result.Error.ToTypedProblem();

    private static Results<NoContent, ProblemHttpResult> ToNoContent(Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();

    private static ProblemHttpResult ToTypedProblem(this Error error) =>
        TypedResults.Problem(
            statusCode: ErrorResults.StatusCodeOf(error.Type), title: error.Message, extensions: ErrorResults.Extensions(error));

    /// <summary>Escrituras sin body: la idempotencia compara solo la ruta.</summary>
    private sealed record NoBody;
}

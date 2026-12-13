using System.Text.Json.Serialization;
using Erp.BuildingBlocks.Authorization;
using Erp.Modules.Identity.Application.Access;
using Erp.Modules.Identity.Domain.Roles;
using FluentValidation;

namespace Erp.Modules.Identity.Endpoints;

/// <summary>Lo que se puede poner en un rol.</summary>
public sealed record AccessCatalogResponse(IReadOnlyList<PermissionResponse> Permissions, IReadOnlyList<LimitDefinitionResponse> Limits);

/// <summary>Permiso que se puede poner en un rol.</summary>
/// <param name="Name"><c>modulo.recurso.accion</c>.</param>
/// <param name="DescriptionKey">Clave de traducción.</param>
/// <param name="IncludedInPlan">Si no, se puede poner en un rol pero no tendrá efecto hasta contratar la funcionalidad.</param>
/// <param name="AdministersTenant">No se concede a través de un rol asignado con alcance.</param>
public sealed record PermissionResponse(string Name, string Module, string DescriptionKey, bool IncludedInPlan, bool AdministersTenant);

/// <summary>Restricción de valor que se puede poner en un rol.</summary>
/// <param name="Kind"><c>percent</c> o <c>amount</c>.</param>
public sealed record LimitDefinitionResponse(string Key, string Kind, string DescriptionKey)
{
    internal static LimitDefinitionResponse From(LimitDefinition limit) =>
        new(limit.Key, limit.Kind == LimitKind.Percent ? "percent" : "amount", limit.DescriptionKey);
}

/// <summary>Rol en una lista, sin su contenido.</summary>
/// <param name="TemplateKey">Clave del rol predefinido (su nombre se traduce), o <c>null</c> si es del tenant.</param>
public sealed record RoleSummaryResponse(Guid Id, string? TemplateKey, string Name, string? Description, int PermissionCount);

public sealed record PredefinedRolesResponse(IReadOnlyList<RoleSummaryResponse> Items);

/// <summary>Rol con todo su contenido.</summary>
/// <param name="Version">Se devuelve al guardar, para detectar cambios simultáneos. <c>0</c> en un rol predefinido.</param>
public sealed record RoleResponse(
    Guid Id,
    string? TemplateKey,
    string Name,
    string? Description,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<RoleLimitDto> Limits,
    uint Version);

/// <summary>Valor máximo de una restricción del rol.</summary>
/// <param name="Maximum">Porcentaje (0–100) o importe, según la restricción. Viaja como texto: un navegador redondearía el número.</param>
/// <param name="Currency">ISO 4217; obligatoria en importes.</param>
public sealed record RoleLimitDto(
    string? Key,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal? Maximum,
    string? Currency);

/// <summary>Contenido completo del rol. Una restricción que no aparece no limita.</summary>
public sealed record CreateRoleRequest(
    string? Name, string? Description, IReadOnlyList<string>? Permissions, IReadOnlyList<RoleLimitDto>? Limits);

public sealed record UpdateRoleRequest(
    string? Name, string? Description, IReadOnlyList<string>? Permissions, IReadOnlyList<RoleLimitDto>? Limits, uint? Version);

/// <summary>Rol que se da a un usuario y dónde vale.</summary>
/// <param name="ScopeKind"><c>company</c>, <c>branch</c> o <c>warehouse</c>; sin él, todo el tenant.</param>
public sealed record AssignRoleRequest(Guid? RoleId, string? ScopeKind, Guid? ScopeId);

public sealed record UserRoleListResponse(IReadOnlyList<UserRoleResponse> Items);

/// <summary>Rol asignado a un usuario, con su alcance.</summary>
/// <param name="Id">Identifica la asignación, para quitarla.</param>
public sealed record UserRoleResponse(Guid Id, Guid RoleId, string? TemplateKey, string RoleName, string? ScopeKind, Guid? ScopeId)
{
    internal static UserRoleResponse From(RoleAssignment assignment) => new(
        assignment.Id,
        assignment.RoleId,
        assignment.TemplateKey,
        assignment.RoleName,
        assignment.Scope is { } scope ? ScopeKinds.ToName(scope.Kind) : null,
        assignment.Scope?.Id);
}

public sealed record SegregationRulesResponse(IReadOnlyList<SegregationRuleResponse> Items);

/// <summary>Segregación de funciones de un tipo de documento.</summary>
/// <param name="Enforced">Quien crea un documento de este tipo no puede aprobarlo.</param>
public sealed record SegregationRuleResponse(string ResourceType, string DescriptionKey, bool Enforced)
{
    internal static SegregationRuleResponse From(SegregationSetting setting) =>
        new(setting.Resource.Type, setting.Resource.DescriptionKey, setting.Enforced);
}

public sealed record UpdateSegregationRuleRequest(bool? Enforced);

internal static class ScopeKinds
{
    private static readonly Dictionary<string, DataScopeKind> ByName = new(StringComparer.Ordinal)
    {
        ["company"] = DataScopeKind.Company,
        ["branch"] = DataScopeKind.Branch,
        ["warehouse"] = DataScopeKind.Warehouse,
    };

    public static string ToName(DataScopeKind kind) => ByName.First(p => p.Value == kind).Key;

    public static DataScopeKind? TryParse(string? name) =>
        name is not null && ByName.TryGetValue(name, out var kind) ? kind : null;
}

internal sealed class RoleLimitValidator : AbstractValidator<RoleLimitDto>
{
    public RoleLimitValidator()
    {
        RuleFor(l => l.Key).NotEmpty();
        RuleFor(l => l.Maximum).NotNull();
    }
}

internal sealed class CreateRoleRequestValidator : AbstractValidator<CreateRoleRequest>
{
    public CreateRoleRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(RoleErrors.NameMaxLength);
        RuleFor(r => r.Description).MaximumLength(RoleErrors.DescriptionMaxLength);
        RuleFor(r => r.Permissions).NotNull();
        RuleForEach(r => r.Permissions).NotEmpty();
        RuleForEach(r => r.Limits).NotNull().SetValidator(new RoleLimitValidator());
        RuleFor(r => r.Limits).Must(HaveDistinctKeys).WithErrorCode(RoleErrors.LimitInvalid.Code);
    }

    internal static bool HaveDistinctKeys(IReadOnlyList<RoleLimitDto>? limits) =>
        limits is null || limits.Select(l => l?.Key).Distinct().Count() == limits.Count;
}

internal sealed class UpdateRoleRequestValidator : AbstractValidator<UpdateRoleRequest>
{
    public UpdateRoleRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(RoleErrors.NameMaxLength);
        RuleFor(r => r.Description).MaximumLength(RoleErrors.DescriptionMaxLength);
        RuleFor(r => r.Permissions).NotNull();
        RuleForEach(r => r.Permissions).NotEmpty();
        RuleForEach(r => r.Limits).NotNull().SetValidator(new RoleLimitValidator());
        RuleFor(r => r.Limits).Must(CreateRoleRequestValidator.HaveDistinctKeys).WithErrorCode(RoleErrors.LimitInvalid.Code);
        RuleFor(r => r.Version).NotNull();
    }
}

internal sealed class AssignRoleRequestValidator : AbstractValidator<AssignRoleRequest>
{
    public AssignRoleRequestValidator()
    {
        RuleFor(r => r.RoleId).NotEmpty();
        RuleFor(r => r.ScopeKind).Must(k => ScopeKinds.TryParse(k) is not null)
            .WithErrorCode(RoleErrors.ScopeInvalid.Code).When(r => r.ScopeKind is not null || r.ScopeId is not null);
        RuleFor(r => r.ScopeId).NotEmpty().When(r => r.ScopeKind is not null);
    }
}

internal sealed class UpdateSegregationRuleRequestValidator : AbstractValidator<UpdateSegregationRuleRequest>
{
    public UpdateSegregationRuleRequestValidator() => RuleFor(r => r.Enforced).NotNull();
}

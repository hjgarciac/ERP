using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Domain.Tenants;

public static class PlatformErrors
{
    public const int NameMaxLength = 200;
    public const int RegionMaxLength = 32;
    public const int ShardKeyMaxLength = 63;
    public const int SchemaVersionMaxLength = 150;

    public static readonly Error NameRequired =
        Error.Validation("platform.tenant.name_required", "El nombre del tenant es obligatorio.");

    public static readonly Error NameTooLong =
        Error.Validation("platform.tenant.name_too_long", $"El nombre admite como máximo {NameMaxLength} caracteres.");

    public static readonly Error PlanRequired =
        Error.Validation("platform.tenant.plan_required", "El plan del tenant es obligatorio.");

    public static readonly Error RegionInvalid =
        Error.Validation("platform.tenant.region_invalid", $"La región es obligatoria (a-z, 0-9, '-', máximo {RegionMaxLength}).");

    public static readonly Error ShardKeyInvalid =
        Error.Validation("platform.shard.key_invalid", $"La clave de shard admite a-z, 0-9 y '_' (máximo {ShardKeyMaxLength}).");

    public static readonly Error ShardNotFound =
        Error.Validation("platform.shard.not_found", "El shard indicado no está registrado.");

    public static readonly Error InvalidTransition =
        Error.Conflict("platform.tenant.invalid_status_transition", "El tenant no admite ese cambio de estado.");

    public static readonly Error AdminInvalid =
        Error.Validation("platform.tenant.admin_invalid", "Usuario, correo, nombre y apellido del administrador son obligatorios.");

    public static readonly Error AdminUsernameTaken =
        Error.Conflict("platform.identity.username_taken", "Ya existe un usuario con ese nombre o correo en el proveedor de identidad.");

    public static readonly Error IdentityProviderFailed =
        new("platform.identity.provisioning_failed", "El proveedor de identidad no pudo crear el usuario administrador.", ErrorType.ExternalFailure);
}

using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Domain.Roles;

public static class RoleErrors
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int LimitKeyMaxLength = 100;

    public static readonly Error NameInvalid =
        Error.Validation("identity.role.name_invalid", $"El nombre es obligatorio (máximo {NameMaxLength} caracteres).");

    public static readonly Error DescriptionTooLong =
        Error.Validation("identity.role.description_too_long", $"La descripción admite {DescriptionMaxLength} caracteres.");

    public static readonly Error PermissionUnknown =
        Error.Validation("identity.role.permission_unknown", "Uno de los permisos no existe.");

    public static readonly Error LimitInvalid =
        Error.Validation("identity.role.limit_invalid", "Una de las restricciones no existe o su valor no es válido.");

    public static readonly Error ScopeInvalid =
        Error.Validation("identity.role.scope_invalid", "La empresa, sucursal o almacén no existe.");

    public static readonly Error AdministratorScope =
        Error.Validation("identity.role.administrator_scope", "El rol de administrador siempre es para todo el tenant.");

    public static readonly Error NotFound =
        Error.NotFound("identity.role.not_found", "El rol no existe.");

    public static readonly Error AssignmentNotFound =
        Error.NotFound("identity.role.assignment_not_found", "El usuario no tiene esa asignación.");

    public static readonly Error NameTaken =
        Error.Conflict("identity.role.name_taken", "Ya hay un rol con ese nombre.");

    public static readonly Error InUse =
        Error.Conflict("identity.role.in_use", "El rol está asignado a algún usuario. Quítelo antes de eliminarlo.");

    public static readonly Error AlreadyAssigned =
        Error.Conflict("identity.role.already_assigned", "El usuario ya tiene ese rol con ese alcance.");

    public static readonly Error Predefined =
        Error.Conflict("identity.role.predefined", "Los roles predefinidos no se pueden cambiar. Duplíquelo para ajustarlo.");

    public static readonly Error AdministratorRequired =
        new("identity.role.administrator_required", "Solo un administrador puede dar o quitar el rol de administrador.", ErrorType.Forbidden);

    public static readonly Error ExceedsOwnAccess =
        new("identity.role.exceeds_own_access", "No puede conceder permisos, alcances o límites mayores que los suyos.", ErrorType.Forbidden);

    public static readonly Error OwnAccess =
        new("identity.role.own_access", "No puede cambiar sus propios roles. Pídaselo a otra persona autorizada.", ErrorType.Forbidden);
}

public static class SegregationErrors
{
    public static readonly Error ResourceNotFound =
        Error.NotFound("identity.segregation.resource_not_found", "Ese tipo de documento no tiene aprobación.");
}

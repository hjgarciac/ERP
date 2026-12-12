using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Domain.Users;

public static class UserErrors
{
    public const int EmailMaxLength = 254;
    public const int NameMaxLength = 100;
    public const int DisplayNameMaxLength = (NameMaxLength * 2) + 1;
    public const int LanguageMaxLength = 16;
    public const int TimeZoneMaxLength = 64;
    public const int SyncErrorMaxLength = 100;

    public static readonly Error EmailInvalid =
        Error.Validation("identity.user.email_invalid", "El correo no es válido.");

    public static readonly Error NameInvalid =
        Error.Validation("identity.user.name_invalid", $"Nombre y apellido son obligatorios (máximo {NameMaxLength} caracteres cada uno).");

    public static readonly Error LanguageInvalid =
        Error.Validation("identity.user.language_invalid", "El idioma debe ser una etiqueta como 'es-CO' o 'en'.");

    public static readonly Error TimeZoneInvalid =
        Error.Validation("identity.user.time_zone_invalid", "La zona horaria debe ser un identificador IANA.");

    public static readonly Error NotFound =
        Error.NotFound("identity.user.not_found", "El usuario no existe.");

    public static readonly Error EmailTaken =
        Error.Conflict("identity.user.email_taken", "Ya hay un usuario con ese correo.");

    public static readonly Error AlreadyBlocked =
        Error.Conflict("identity.user.already_blocked", "El usuario ya está bloqueado.");

    public static readonly Error NotBlocked =
        Error.Conflict("identity.user.not_blocked", "El usuario no está bloqueado.");

    public static readonly Error NotInvited =
        Error.Conflict("identity.user.not_invited", "Solo se puede reenviar la invitación a quien aún no ha entrado.");

    public static readonly Error InvitationTooSoon =
        Error.Conflict("identity.user.invitation_too_soon", "La invitación se envió hace un momento. Espere antes de reenviarla.");

    public static readonly Error AdministratorRequired =
        new("identity.user.administrator_required", "Solo un administrador puede invitar a otro administrador.", ErrorType.Forbidden);

    public static readonly Error CannotBlockSelf =
        Error.Conflict("identity.user.cannot_block_self", "No puede bloquear su propio usuario.");

    public static readonly Error LastAdministrator =
        Error.Conflict("identity.user.last_administrator", "Es el único administrador activo: el tenant quedaría sin quien lo administre.");
}

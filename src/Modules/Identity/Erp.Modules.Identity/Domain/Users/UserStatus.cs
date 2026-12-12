namespace Erp.Modules.Identity.Domain.Users;

public enum UserStatus
{
    /// <summary>Invitado: aún no ha entrado por primera vez.</summary>
    Invited = 1,
    Active = 2,
    Blocked = 3,
}

/// <summary>Si la cuenta del proveedor de identidad refleja lo que dice la ficha.</summary>
public enum IdentitySyncStatus
{
    Pending = 1,
    Synced = 2,

    /// <summary>No se arregla reintentando (p. ej. correo ya usado); requiere que alguien intervenga.</summary>
    Failed = 3,
}

/// <summary>Nombres estables (BD, API) de los estados.</summary>
public static class UserStatusNames
{
    public const string Invited = "invited";
    public const string Active = "active";
    public const string Blocked = "blocked";
    public const string SyncPending = "pending";
    public const string Synced = "synced";
    public const string SyncFailed = "failed";

    public static string ToName(UserStatus status) => status switch
    {
        UserStatus.Invited => Invited,
        UserStatus.Active => Active,
        UserStatus.Blocked => Blocked,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static UserStatus? TryParse(string? name) => name switch
    {
        Invited => UserStatus.Invited,
        Active => UserStatus.Active,
        Blocked => UserStatus.Blocked,
        _ => null,
    };

    public static UserStatus Parse(string name) =>
        TryParse(name) ?? throw new ArgumentOutOfRangeException(nameof(name), name, null);

    public static string ToName(IdentitySyncStatus status) => status switch
    {
        IdentitySyncStatus.Pending => SyncPending,
        IdentitySyncStatus.Synced => Synced,
        IdentitySyncStatus.Failed => SyncFailed,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static IdentitySyncStatus ParseSync(string name) => name switch
    {
        SyncPending => IdentitySyncStatus.Pending,
        Synced => IdentitySyncStatus.Synced,
        SyncFailed => IdentitySyncStatus.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}

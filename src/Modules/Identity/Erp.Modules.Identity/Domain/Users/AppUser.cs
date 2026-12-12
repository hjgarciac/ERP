using System.Net.Mail;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Domain.Users;

/// <summary>
/// Usuario de un tenant. El ERP manda en su estado, idioma y zona horaria; el proveedor de identidad, en sus
/// credenciales, correo y nombre (el usuario los cambia allí y la ficha los copia al entrar).
/// </summary>
public sealed class AppUser : TenantOwnedAggregateRoot<Guid>
{
    /// <summary>Espera mínima entre dos correos de invitación a la misma persona.</summary>
    public static readonly TimeSpan InvitationCooldown = TimeSpan.FromMinutes(1);

    private AppUser(Guid id, string email, string firstName, string lastName, string language, string timeZone, bool isAdministrator)
        : base(id)
    {
        Email = email;
        FirstName = firstName;
        LastName = lastName;
        DisplayName = FullName(firstName, lastName);
        Language = language;
        TimeZone = timeZone;
        IsAdministrator = isAdministrator;
        Status = UserStatus.Invited;
        SyncStatus = IdentitySyncStatus.Pending;
    }

    /// <summary>Claim <c>sub</c> de sus tokens; <c>null</c> hasta que el worker crea la cuenta.</summary>
    public Guid? KeycloakSubject { get; private set; }

    /// <summary>En minúsculas; único en el tenant.</summary>
    public string Email { get; private set; }

    public string FirstName { get; private set; }

    public string LastName { get; private set; }

    public string DisplayName { get; private set; }

    public UserStatus Status { get; private set; }

    public string Language { get; private set; }

    public string TimeZone { get; private set; }

    /// <summary>
    /// Administrador del tenant: tiene todos los permisos. Es el rol predefinido de administrador, guardado en la ficha
    /// para poder bloquear a la vez las filas de todos y no dejar al tenant sin ninguno.
    /// </summary>
    public bool IsAdministrator { get; private set; }

    public IdentitySyncStatus SyncStatus { get; private set; }

    /// <summary>Código estable del motivo cuando <see cref="SyncStatus"/> es <see cref="IdentitySyncStatus.Failed"/>.</summary>
    public string? SyncError { get; private set; }

    public DateTimeOffset? InvitationRequestedAt { get; private set; }

    public DateTimeOffset? InvitationSentAt { get; private set; }

    /// <summary>Primera entrada al ERP.</summary>
    public DateTimeOffset? ActivatedAt { get; private set; }

    public DateTimeOffset? BlockedAt { get; private set; }

    /// <summary>Día 1 (UTC) del último mes en que usó el ERP.</summary>
    public DateOnly? LastActiveMonth { get; private set; }

    /// <summary>Hay una invitación pedida que aún no salió.</summary>
    public bool InvitationPending =>
        Status == UserStatus.Invited && InvitationRequestedAt is { } requested && (InvitationSentAt is not { } sent || sent < requested);

    public static Result<AppUser> Invite(
        string? email, string? firstName, string? lastName, UserPreferences preferences, bool isAdministrator, DateTimeOffset now)
    {
        var created = Create(email, firstName, lastName, preferences, isAdministrator);
        if (created.IsSuccess)
        {
            created.Value.InvitationRequestedAt = now;
        }

        return created;
    }

    /// <summary>Ficha de alguien cuya cuenta ya existe en el proveedor de identidad (no se le envía invitación).</summary>
    public static Result<AppUser> Register(
        Guid subject, string? email, string? firstName, string? lastName, UserPreferences preferences, bool isAdministrator)
    {
        var created = Create(email, firstName, lastName, preferences, isAdministrator);
        if (created.IsSuccess)
        {
            created.Value.LinkAccount(subject);
            created.Value.MarkSynced();
        }

        return created;
    }

    public Result Block(DateTimeOffset now)
    {
        if (Status == UserStatus.Blocked)
        {
            return Result.Failure(UserErrors.AlreadyBlocked);
        }

        Status = UserStatus.Blocked;
        BlockedAt = now;
        SyncStatus = IdentitySyncStatus.Pending;
        return Result.Success();
    }

    /// <summary>Quita el bloqueo. Quien nunca entró vuelve a estar invitado.</summary>
    public Result Activate()
    {
        if (Status != UserStatus.Blocked)
        {
            return Result.Failure(UserErrors.NotBlocked);
        }

        Status = ActivatedAt is null ? UserStatus.Invited : UserStatus.Active;
        BlockedAt = null;
        SyncStatus = IdentitySyncStatus.Pending;
        return Result.Success();
    }

    public Result RequestInvitation(DateTimeOffset now)
    {
        if (Status != UserStatus.Invited)
        {
            return Result.Failure(UserErrors.NotInvited);
        }

        if (InvitationRequestedAt is { } last && now - last < InvitationCooldown)
        {
            return Result.Failure(UserErrors.InvitationTooSoon);
        }

        InvitationRequestedAt = now;
        SyncStatus = IdentitySyncStatus.Pending;
        SyncError = null;
        return Result.Success();
    }

    public void MarkInvitationSent(DateTimeOffset now) => InvitationSentAt = now;

    /// <summary>Entró con un token válido: la primera vez completa la invitación. Devuelve si cambió de estado.</summary>
    public bool RecordAccess(DateTimeOffset now)
    {
        if (Status != UserStatus.Invited)
        {
            return false;
        }

        Status = UserStatus.Active;
        ActivatedAt = now;
        return true;
    }

    /// <summary>Usó el ERP. Devuelve si es la primera vez en el mes.</summary>
    public bool RecordActivity(DateTimeOffset now)
    {
        var month = new DateOnly(now.UtcDateTime.Year, now.UtcDateTime.Month, 1);
        if (LastActiveMonth >= month)
        {
            return false;
        }

        LastActiveMonth = month;
        return true;
    }

    /// <summary>Quien llama comprueba que quede otro administrador activo.</summary>
    public void SetAdministrator(bool administrator) => IsAdministrator = administrator;

    public void ChangePreferences(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (Language == preferences.Language && TimeZone == preferences.TimeZone)
        {
            return;
        }

        Language = preferences.Language;
        TimeZone = preferences.TimeZone;
        SyncStatus = IdentitySyncStatus.Pending;
    }

    /// <summary>
    /// Copia correo y nombre de la cuenta (claims de un token ya validado). Ignora valores ausentes o inválidos. Devuelve
    /// si algo cambió.
    /// </summary>
    public bool CopyAccountDetails(string? email, string? firstName, string? lastName)
    {
        var newEmail = NormalizeEmail(email) ?? Email;
        var newFirst = NormalizeName(firstName) ?? FirstName;
        var newLast = NormalizeName(lastName) ?? LastName;
        if (newEmail == Email && newFirst == FirstName && newLast == LastName)
        {
            return false;
        }

        (Email, FirstName, LastName) = (newEmail, newFirst, newLast);
        DisplayName = FullName(newFirst, newLast);
        return true;
    }

    /// <summary>Enlaza la cuenta creada en el proveedor de identidad. No se puede cambiar por otra.</summary>
    public void LinkAccount(Guid subject)
    {
        if (subject == Guid.Empty || (KeycloakSubject is { } current && current != subject))
        {
            throw new DomainException("La ficha ya está enlazada a otra cuenta del proveedor de identidad.");
        }

        KeycloakSubject = subject;
    }

    public void MarkSynced()
    {
        SyncStatus = IdentitySyncStatus.Synced;
        SyncError = null;
    }

    public void MarkSyncFailed(string errorCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        SyncStatus = IdentitySyncStatus.Failed;
        SyncError = errorCode;
    }

    internal static string? NormalizeEmail(string? email)
    {
        email = email?.Trim();
        return email is { Length: > 0 and <= UserErrors.EmailMaxLength } &&
            MailAddress.TryCreate(email, out var parsed) && parsed.Address == email
#pragma warning disable CA1308 // Forma canónica: el proveedor de identidad guarda los correos en minúsculas.
            ? email.ToLowerInvariant()
#pragma warning restore CA1308
            : null;
    }

    private static Result<AppUser> Create(
        string? email, string? firstName, string? lastName, UserPreferences preferences, bool isAdministrator)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (NormalizeEmail(email) is not { } validEmail)
        {
            return Result.Failure<AppUser>(UserErrors.EmailInvalid);
        }

        return NormalizeName(firstName) is { } first && NormalizeName(lastName) is { } last
            ? Result.Success(new AppUser(
                Guid.CreateVersion7(), validEmail, first, last, preferences.Language, preferences.TimeZone, isAdministrator))
            : Result.Failure<AppUser>(UserErrors.NameInvalid);
    }

    private static string? NormalizeName(string? name)
    {
        name = name?.Trim();
        return name is { Length: > 0 and <= UserErrors.NameMaxLength } ? name : null;
    }

    private static string FullName(string firstName, string lastName) => $"{firstName} {lastName}";
}

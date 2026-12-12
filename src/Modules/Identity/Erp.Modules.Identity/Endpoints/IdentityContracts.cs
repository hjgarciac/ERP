using Erp.Modules.Identity.Domain.Users;
using FluentValidation;

namespace Erp.Modules.Identity.Endpoints;

/// <summary>Sin idioma o zona horaria se usan los de quien invita.</summary>
public sealed record InviteUserRequest(
    string? Email, string? FirstName, string? LastName, string? Language, string? TimeZone, bool IsAdministrator = false);

public sealed record UpdateProfileRequest(string? Language, string? TimeZone);

public sealed record UpdateSecurityPolicyRequest(bool? MfaRequired);

public sealed record SecurityPolicyResponse(bool MfaRequired);

/// <param name="Status"><c>invited</c>, <c>active</c> o <c>blocked</c>.</param>
/// <param name="SyncStatus"><c>pending</c>, <c>synced</c> o <c>failed</c>: si la cuenta de acceso refleja esta ficha.</param>
/// <param name="SyncError">Código de error cuando <paramref name="SyncStatus"/> es <c>failed</c>.</param>
public sealed record UserResponse(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    string DisplayName,
    string Status,
    string Language,
    string TimeZone,
    bool IsAdministrator,
    string SyncStatus,
    string? SyncError,
    DateTimeOffset? InvitationSentAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? BlockedAt)
{
    internal static UserResponse From(AppUser user) => new(
        user.Id,
        user.Email,
        user.FirstName,
        user.LastName,
        user.DisplayName,
        UserStatusNames.ToName(user.Status),
        user.Language,
        user.TimeZone,
        user.IsAdministrator,
        UserStatusNames.ToName(user.SyncStatus),
        user.SyncError,
        user.InvitationSentAt,
        user.ActivatedAt,
        user.BlockedAt);
}

public sealed record SessionListResponse(IReadOnlyList<SessionResponse> Items);

/// <param name="IsCurrent">Es la sesión desde la que se hace la petición.</param>
public sealed record SessionResponse(
    string Id, string? IpAddress, DateTimeOffset StartedAt, DateTimeOffset LastAccessAt, bool IsCurrent);

internal sealed class InviteUserRequestValidator : AbstractValidator<InviteUserRequest>
{
    public InviteUserRequestValidator()
    {
        RuleFor(r => r.Email).NotEmpty();
        RuleFor(r => r.Email).Must(e => AppUser.NormalizeEmail(e) is not null)
            .WithErrorCode(UserErrors.EmailInvalid.Code).When(r => !string.IsNullOrWhiteSpace(r.Email));
        RuleFor(r => r.FirstName).NotEmpty().MaximumLength(UserErrors.NameMaxLength);
        RuleFor(r => r.LastName).NotEmpty().MaximumLength(UserErrors.NameMaxLength);
        RuleFor(r => r.Language).Must(l => UserPreferences.IsValidLanguage(l))
            .WithErrorCode(UserErrors.LanguageInvalid.Code).When(r => r.Language is not null);
        RuleFor(r => r.TimeZone).Must(z => UserPreferences.IsValidTimeZone(z))
            .WithErrorCode(UserErrors.TimeZoneInvalid.Code).When(r => r.TimeZone is not null);
    }
}

internal sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(r => r.Language).Must(l => UserPreferences.IsValidLanguage(l)).WithErrorCode(UserErrors.LanguageInvalid.Code);
        RuleFor(r => r.TimeZone).Must(z => UserPreferences.IsValidTimeZone(z)).WithErrorCode(UserErrors.TimeZoneInvalid.Code);
    }
}

internal sealed class UpdateSecurityPolicyRequestValidator : AbstractValidator<UpdateSecurityPolicyRequest>
{
    public UpdateSecurityPolicyRequestValidator() => RuleFor(r => r.MfaRequired).NotNull();
}

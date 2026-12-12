using Erp.BuildingBlocks.Auditing;
using Erp.Modules.Identity.Application;
using Erp.Modules.Identity.Application.Events;
using Erp.Modules.Identity.Application.IdentityProvider;

namespace Erp.UnitTests.Identity;

public sealed class SecurityEventMapTests
{
    [Theory]
    [InlineData("LOGIN", null, null, SecurityCodes.Login, SecurityOutcome.Succeeded)]
    [InlineData("LOGOUT", null, null, SecurityCodes.Logout, SecurityOutcome.Succeeded)]
    [InlineData("LOGIN_ERROR", "invalid_user_credentials", null, SecurityCodes.LoginFailed, SecurityOutcome.Denied)]
    [InlineData("LOGIN_ERROR", "invalid_user_credentials", "selected_credential_id=x", SecurityCodes.MfaFailed, SecurityOutcome.Denied)]
    [InlineData("LOGIN_ERROR", "user_disabled", null, SecurityCodes.LoginWhileBlocked, SecurityOutcome.Denied)]
    [InlineData("LOGIN_ERROR", "user_temporarily_disabled", "selected_credential_id=x", SecurityCodes.LoginWhileBlocked, SecurityOutcome.Denied)]
    [InlineData("UPDATE_CREDENTIAL", null, "credential_type=password", SecurityCodes.PasswordChanged, SecurityOutcome.Succeeded)]
    [InlineData("UPDATE_CREDENTIAL", null, "credential_type=otp", SecurityCodes.MfaConfigured, SecurityOutcome.Succeeded)]
    [InlineData("UPDATE_CREDENTIAL_ERROR", "invalid", "credential_type=password", SecurityCodes.PasswordChangeFailed, SecurityOutcome.Denied)]
    [InlineData("UPDATE_CREDENTIAL_ERROR", "invalid", "credential_type=otp", SecurityCodes.MfaFailed, SecurityOutcome.Denied)]
    [InlineData("REMOVE_CREDENTIAL", null, "credential_type=otp", SecurityCodes.MfaRemoved, SecurityOutcome.Succeeded)]
    [InlineData("USER_DISABLED_BY_TEMPORARY_LOCKOUT", null, null, SecurityCodes.AccountLocked, SecurityOutcome.Denied)]
    public void Keycloak_events_become_stable_codes(string type, string? error, string? detail, string code, SecurityOutcome outcome)
    {
        var source = Event(type, error, detail);

        var mapped = SecurityEventMap.Map(source).ShouldNotBeNull();

        (mapped.Event.Code, mapped.Event.Outcome).ShouldBe((code, outcome));
        (mapped.Id, mapped.OccurredAt, mapped.Event.UserId).ShouldBe((source.Id, source.OccurredAt, source.Subject));
        SecurityEventMap.RequiresSync(mapped).ShouldBe(code == SecurityCodes.MfaRemoved);
    }

    [Theory]
    [InlineData("UPDATE_PASSWORD")]
    [InlineData("UPDATE_TOTP")]
    [InlineData("REFRESH_TOKEN")]
    public void Duplicates_and_irrelevant_events_are_ignored(string type) =>
        SecurityEventMap.Map(Event(type, null, "credential_type=otp")).ShouldBeNull();

    private static AccountEvent Event(string type, string? error, string? detail) => new(
        Guid.NewGuid(),
        DateTimeOffset.UtcNow,
        type,
        Guid.NewGuid(),
        "sesion",
        null,
        error,
        detail?.Split('=') is [var key, var value] ? new Dictionary<string, string> { [key] = value } : []);
}

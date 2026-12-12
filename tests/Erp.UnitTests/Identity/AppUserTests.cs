using Erp.Modules.Identity.Domain.Security;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Domain;

namespace Erp.UnitTests.Identity;

public sealed class AppUserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);

    private static UserPreferences Preferences => UserPreferences.Create("es-CO", "America/Bogota").Value;

    [Fact]
    public void An_invited_user_has_a_normalized_email_and_a_pending_invitation()
    {
        var user = Invite(" Ana.Perez@Example.COM ");

        user.Email.ShouldBe("ana.perez@example.com");
        user.DisplayName.ShouldBe("Ana Pérez");
        user.Status.ShouldBe(UserStatus.Invited);
        user.KeycloakSubject.ShouldBeNull();
        user.InvitationPending.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sin-arroba")]
    [InlineData("Ana <ana@example.com>")]
    public void An_invalid_email_is_rejected(string? email) =>
        AppUser.Invite(email, "Ana", "Pérez", Preferences, false, Now).Error.ShouldBe(UserErrors.EmailInvalid);

    [Fact]
    public void The_first_access_activates_an_invited_user_only_once()
    {
        var user = Invite();

        user.RecordAccess(Now).ShouldBeTrue();
        user.RecordAccess(Now.AddHours(1)).ShouldBeFalse();

        user.Status.ShouldBe(UserStatus.Active);
        user.ActivatedAt.ShouldBe(Now);
    }

    [Fact]
    public void Access_does_not_activate_a_blocked_user()
    {
        var user = Invite();
        user.Block(Now).IsSuccess.ShouldBeTrue();

        user.RecordAccess(Now).ShouldBeFalse();

        user.Status.ShouldBe(UserStatus.Blocked);
        user.InvitationPending.ShouldBeFalse("A un bloqueado no se le envía la invitación pendiente.");
    }

    [Fact]
    public void Activating_restores_the_state_before_the_block()
    {
        var never = Invite();
        var entered = Invite();
        entered.RecordAccess(Now);
        foreach (var user in new[] { never, entered })
        {
            user.Block(Now).IsSuccess.ShouldBeTrue();
            user.Block(Now).Error.ShouldBe(UserErrors.AlreadyBlocked);
            user.Activate().IsSuccess.ShouldBeTrue();
            user.BlockedAt.ShouldBeNull();
        }

        never.Status.ShouldBe(UserStatus.Invited);
        entered.Status.ShouldBe(UserStatus.Active);
        entered.Activate().Error.ShouldBe(UserErrors.NotBlocked);
    }

    [Fact]
    public void An_invitation_is_resent_only_after_the_cooldown_and_only_to_who_has_not_entered()
    {
        var user = Invite();
        user.MarkInvitationSent(Now);
        user.InvitationPending.ShouldBeFalse();

        user.RequestInvitation(Now.AddSeconds(59)).Error.ShouldBe(UserErrors.InvitationTooSoon);
        user.RequestInvitation(Now.AddSeconds(60)).IsSuccess.ShouldBeTrue();
        user.InvitationPending.ShouldBeTrue();

        user.RecordAccess(Now);
        user.RequestInvitation(Now.AddDays(1)).Error.ShouldBe(UserErrors.NotInvited);
    }

    [Fact]
    public void A_linked_account_cannot_be_replaced()
    {
        var user = Invite();
        var subject = Guid.CreateVersion7();
        user.LinkAccount(subject);
        user.LinkAccount(subject);

        Should.Throw<DomainException>(() => user.LinkAccount(Guid.CreateVersion7()));
    }

    [Fact]
    public void Account_details_are_copied_ignoring_missing_or_invalid_values()
    {
        var user = Invite();

        user.CopyAccountDetails(null, " ", "no-cambia-nada".PadRight(200, 'x')).ShouldBeFalse();
        user.CopyAccountDetails("nueva@example.com", "Ana María", null).ShouldBeTrue();

        (user.Email, user.DisplayName).ShouldBe(("nueva@example.com", "Ana María Pérez"));
    }

    [Theory]
    [InlineData("es-CO", "America/Bogota", true)]
    [InlineData("en", "UTC", true)]
    [InlineData("es-419", "America/Argentina/Buenos_Aires", true)]
    [InlineData("español", "America/Bogota", false)]
    [InlineData("es-CO", "Bogotá", false)]
    [InlineData("es-CO", "-05:00", false)]
    [InlineData(null, null, false)]
    public void Preferences_accept_only_language_tags_and_iana_zones(string? language, string? timeZone, bool valid) =>
        UserPreferences.Create(language, timeZone).IsSuccess.ShouldBe(valid);

    [Fact]
    public void Mfa_is_required_by_the_tenant_or_by_any_of_the_users_roles()
    {
        var (role, other) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var policy = SecurityPolicy.CreateDefault();
        policy.RequiresMfaFor([role]).ShouldBeFalse();

        policy.RequireMfaForRoles([role, role]);
        policy.MfaRequiredRoleIds.ShouldBe([role]);
        policy.RequiresMfaFor([other, role]).ShouldBeTrue();
        policy.RequiresMfaFor([other]).ShouldBeFalse();

        policy.RequireMfa(true).ShouldBeTrue();
        policy.RequireMfa(true).ShouldBeFalse("No hubo cambio.");
        policy.RequiresMfaFor([]).ShouldBeTrue();
    }

    private static AppUser Invite(string email = "ana@example.com") =>
        AppUser.Invite(email, "Ana", "Pérez", Preferences, isAdministrator: false, Now).Value;
}

using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Identity.Domain.Security;
using Erp.Modules.Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Identity.Infrastructure;

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public const string Table = "app_user";
    private const int StatusMaxLength = 16;

    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_app_user_status", "status IN ('invited', 'active', 'blocked')");
            table.HasCheckConstraint("ck_app_user_sync_status", "sync_status IN ('pending', 'synced', 'failed')");
        });
        builder.HasKey(u => new { u.TenantId, u.Id });
        builder.Property(u => u.TenantId).HasColumnOrder(0);
        builder.Property(u => u.Id).HasColumnOrder(1).ValueGeneratedNever();

        builder.Property(u => u.Email).HasMaxLength(UserErrors.EmailMaxLength);
        builder.Property(u => u.FirstName).HasMaxLength(UserErrors.NameMaxLength);
        builder.Property(u => u.LastName).HasMaxLength(UserErrors.NameMaxLength);
        builder.Property(u => u.DisplayName).HasMaxLength(UserErrors.DisplayNameMaxLength);
        builder.Property(u => u.Language).HasMaxLength(UserErrors.LanguageMaxLength);
        builder.Property(u => u.TimeZone).HasMaxLength(UserErrors.TimeZoneMaxLength);
        builder.Property(u => u.SyncError).HasMaxLength(UserErrors.SyncErrorMaxLength);
        builder.Property(u => u.Status).HasMaxLength(StatusMaxLength)
            .HasConversion(s => UserStatusNames.ToName(s), s => UserStatusNames.Parse(s));
        builder.Property(u => u.SyncStatus).HasMaxLength(StatusMaxLength)
            .HasConversion(s => UserStatusNames.ToName(s), s => UserStatusNames.ParseSync(s));

        builder.HasIndex(u => new { u.TenantId, u.Email }).IsUnique();
        builder.HasIndex(u => new { u.TenantId, u.KeycloakSubject }).IsUnique();
        // Orden por defecto de la lista de usuarios.
        builder.HasIndex(u => new { u.TenantId, u.DisplayName, u.Id });

        builder.UseXminConcurrency();
        builder.Ignore(u => u.DomainEvents);
        builder.Ignore(u => u.InvitationPending);
    }
}

internal sealed class SecurityPolicyConfiguration : IEntityTypeConfiguration<SecurityPolicy>
{
    public const string Table = "security_policy";

    public void Configure(EntityTypeBuilder<SecurityPolicy> builder)
    {
        builder.ToTable(Table);
        builder.HasKey(p => new { p.TenantId, p.Id });
        builder.Property(p => p.TenantId).HasColumnOrder(0);
        builder.Property(p => p.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property<List<Guid>>("_mfaRequiredRoleIds").HasColumnName("mfa_required_role_ids").IsRequired();

        builder.UseXminConcurrency();
        builder.Ignore(p => p.MfaRequiredRoleIds);
        builder.Ignore(p => p.DomainEvents);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Platform.Infrastructure.Idempotency;

internal sealed class IdempotencyRequestConfiguration : IEntityTypeConfiguration<IdempotencyRequest>
{
    public void Configure(EntityTypeBuilder<IdempotencyRequest> builder)
    {
        builder.ToTable("idempotency_request");
        builder.HasKey(r => new { r.Scope, r.Key });
        builder.Property(r => r.Scope).HasMaxLength(IdempotencyRequest.ScopeMaxLength);
        builder.Property(r => r.Key).HasMaxLength(Erp.BuildingBlocks.Idempotency.IdempotencyEndpointExtensions.MaxKeyLength);
        builder.Property(r => r.RequestHash).HasMaxLength(IdempotencyRequest.RequestHashLength).IsFixedLength().IsRequired();
        builder.Property(r => r.ResponseContentType).HasMaxLength(100);
        builder.HasIndex(r => r.ExpiresAt);
        builder.Ignore(r => r.IsCompleted);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

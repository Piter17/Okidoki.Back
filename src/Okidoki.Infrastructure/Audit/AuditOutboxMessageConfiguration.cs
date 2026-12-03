using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Audit;

public sealed class AuditOutboxMessageConfiguration : IEntityTypeConfiguration<AuditOutboxMessage>
{
    public void Configure(EntityTypeBuilder<AuditOutboxMessage> entity)
    {
        entity.ToTable("AuditOutbox");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Environment).HasMaxLength(32);
        entity.Property(x => x.Region).HasMaxLength(32);
        entity.Property(x => x.Payload);
        entity.Property(x => x.LastError).HasMaxLength(2048);

        entity.HasIndex(x => new
        {
            x.Environment,
            x.Region,
            x.QuarantinedAtUtc,
            x.CreatedAtUtc,
            x.Id,
        });
        entity.HasIndex(x => new
        {
            x.Environment,
            x.Region,
            x.QuarantinedAtUtc,
            x.BatchId,
        });
        entity.HasIndex(x => new
        {
            x.Environment,
            x.Region,
            x.QuarantinedAtUtc,
            x.LeaseUntilUtc,
            x.CreatedAtUtc,
        });
    }
}

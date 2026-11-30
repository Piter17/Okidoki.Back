using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Okidoki.Domain.Entities;

namespace Okidoki.Infrastructure.Audit;

public sealed class AuditLogEntryConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> entity)
    {
        entity.ToTable("AuditLog");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();

        entity.Property(x => x.Action).HasMaxLength(128);
        entity.Property(x => x.Category).HasMaxLength(64);
        entity.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(16);
        entity.Property(x => x.ActorKind).HasMaxLength(32);
        entity.Property(x => x.ActorId).HasMaxLength(64);
        entity.Property(x => x.OnBehalfOfId).HasMaxLength(64);
        entity.Property(x => x.TargetKind).HasMaxLength(64);
        entity.Property(x => x.TargetId).HasMaxLength(128);
        entity.Property(x => x.Reason).HasMaxLength(1024);
        entity.Property(x => x.FailureCode).HasMaxLength(256);
        entity.Property(x => x.MessageType).HasMaxLength(512);
        entity.Property(x => x.CorrelationId).HasMaxLength(128);
        entity.Property(x => x.Duration).HasConversion<long>();
        entity
            .Property(x => x.Properties)
            .HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default),
                json =>
                    JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonSerializerOptions.Default)
                    ?? new Dictionary<string, string>(),
                new ValueComparer<Dictionary<string, string>>(
                    (left, right) => left!.Count == right!.Count && !left.Except(right).Any(),
                    value => value.Aggregate(0, (hash, pair) => HashCode.Combine(hash, pair.Key, pair.Value)),
                    value => new Dictionary<string, string>(value)
                )
            );

        entity.HasIndex(x => x.OccurredAtUtc);
        entity.HasIndex(x => new { x.ActorId, x.Id });
        entity.HasIndex(x => new { x.TargetKind, x.TargetId, x.Id });
        entity.HasIndex(x => new { x.Action, x.Id });
    }
}

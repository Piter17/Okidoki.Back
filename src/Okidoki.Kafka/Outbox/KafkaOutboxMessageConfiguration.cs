using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Okidoki.Kafka.Outbox;

public sealed class KafkaOutboxMessageConfiguration
    : IEntityTypeConfiguration<KafkaOutboxMessage>
{
    public void Configure(EntityTypeBuilder<KafkaOutboxMessage> entity)
    {
        entity.ToTable("KafkaOutbox");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedOnAdd();
        entity.HasIndex(x => x.EventId).IsUnique();
        entity.Property(x => x.EventType).HasMaxLength(200);
        entity.Property(x => x.LastError).HasMaxLength(2048);
        entity.HasIndex(x => new { x.NextAttemptAtUtc, x.CreatedAtUtc, x.Id });
    }
}

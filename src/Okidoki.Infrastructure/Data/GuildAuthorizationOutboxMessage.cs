namespace Okidoki.Infrastructure.Data;

public sealed class GuildAuthorizationOutboxMessage
{
    public long Id { get; set; }
    public long GuildId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

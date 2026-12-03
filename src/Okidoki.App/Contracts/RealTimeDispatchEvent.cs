using System.Text.Json;

namespace Okidoki.App.Contracts;

public sealed record RealTimeDispatchEvent(
    string EventType,
    IReadOnlyList<long> RecipientIds,
    JsonElement Payload)
{
    public static RealTimeDispatchEvent Create<TPayload>(
        string eventType,
        IEnumerable<long> recipientIds,
        TPayload payload)
    {
        return new(
            eventType,
            recipientIds.Distinct().Order().ToArray(),
            JsonSerializer.SerializeToElement(payload, JsonOptions));
    }

    public TPayload GetPayload<TPayload>() =>
        Payload.Deserialize<TPayload>(JsonOptions)
        ?? throw new JsonException($"Real-time event {EventType} has a null payload.");

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

public static class RealTimeEventTypes
{
    public const string AddMessage = "message.add";
    public const string EditMessage = "message.edit";
    public const string DeleteMessage = "message.delete";
    public const string FriendRequest = "friend.request";
    public const string FriendRequestRevoked = "friend.request-revoked";
    public const string FriendAdded = "friend.added";
    public const string JoinGuild = "guild.join";
    public const string LeaveGuild = "guild.leave";
    public const string AddChannel = "channel.added";
    public const string RemoveChannel = "channel.removed";
    public const string Typing = "channel.typing";
    public const string GuildProfileChanged = "guild.profile-changed";
    public const string UserProfileChanged = "user.profile-changed";
    public const string UserOnlineStateChanged = "user.presence-changed";
}

public sealed record RemovedChannelPayload(long GuildId, long ChannelId);
public sealed record TypingPayload(long ChannelId, long UserId, DateTime DateTime);
public sealed record UserPresencePayload(long UserId, UserOnlineState State);

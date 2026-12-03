namespace Okidoki.Domain.Entities;

public enum GuildEventType
{
    ChannelCreated,
    ChannelRemoved,
    UserKicked,
    UserLeft,
    UserJoined,
    RoleAssign,
    RoleUnassign,
    RoleCreated,
    RoleRemoved,
}

public abstract class GuildEvent
{
    public long Id { get; set; }
    public long GuildId { get; set; }
    public Guild Guild { get; set; } = null!;
    public long ActorId { get; set; }
    public User Actor { get; set; } = null!;
    public string? ActorNickname { get; set; }
    public required string ActorUsername { get; set; }
    public DateTime Timestamp { get; set; }

    protected GuildEvent() { }

    public GuildEvent(long id, Guild guild, User actor, DateTime timestamp)
    {
        Id = id;
        GuildId = guild.Id;
        Guild = guild;
        ActorId = actor.Id;
        Actor = actor;
        ActorNickname = actor.Nickname;
        ActorUsername = actor.Username;
        Timestamp = timestamp;
    }
}

public abstract class ChannelEvent : GuildEvent
{
    public long ChannelId { get; set; }
    public string ChannelName { get; set; } = null!;
    public GuildChannel Channel { get; set; } = null!;

    protected ChannelEvent() { }

    public ChannelEvent(long id, Guild guild, GuildChannel channel, User actor, DateTime timestamp)
        : base(id, guild, actor, timestamp)
    {
        ChannelId = channel.Id;
        ChannelName = channel.Name;
        Channel = channel;
    }
}

public abstract class UserEvent : GuildEvent
{
    protected UserEvent() { }

    public UserEvent(long id, Guild guild, User user, User actor, DateTime timestamp)
        : base(id, guild, actor, timestamp)
    {
        User = user;
        UserId = user.Id;
        Username = user.Username;
        UserNick = user.Nickname;
    }

    public User User { get; set; } = null!;
    public long UserId { get; set; }
    public string Username { get; set; } = null!;
    public string? UserNick { get; set; }
}

public abstract class RoleEvent : GuildEvent
{
    protected RoleEvent() { }

    public RoleEvent(long id, Guild guild, GuildRole role, User actor, DateTime timestamp)
        : base(id, guild, actor, timestamp)
    {
        Role = role;
        RoleId = role.Id;
        RoleName = role.Name;
    }

    public GuildRole Role { get; set; } = null!;
    public long RoleId { get; set; }
    public string RoleName { get; set; } = null!;
}

public abstract class SetRoleEvent : RoleEvent
{
    protected SetRoleEvent() { }

    public SetRoleEvent(
        long id,
        Guild guild,
        GuildRole role,
        User user,
        User actor,
        DateTime timestamp
    )
        : base(id, guild, role, actor, timestamp)
    {
        User = user;
        UserId = user.Id;
        Username = user.Username;
        UserNick = user.Nickname;
    }

    public User User { get; set; } = null!;
    public long UserId { get; set; }
    public string Username { get; set; } = null!;
    public string? UserNick { get; set; }
}

public abstract class UserSelfEvent : UserEvent
{
    protected UserSelfEvent() { }

    public UserSelfEvent(long id, Guild guild, User actor, DateTime timestamp)
        : base(id, guild, actor, actor, timestamp) { }
}

public class ChannelAddedEvent : ChannelEvent
{
    protected ChannelAddedEvent() { }

    public ChannelAddedEvent(
        long id,
        Guild guild,
        GuildChannel channel,
        User actor,
        DateTime timestamp
    )
        : base(id, guild, channel, actor, timestamp) { }
}

public class ChannelRemovedEvent : ChannelEvent
{
    protected ChannelRemovedEvent() { }

    public ChannelRemovedEvent(
        long id,
        Guild guild,
        GuildChannel channel,
        User actor,
        DateTime timestamp
    )
        : base(id, guild, channel, actor, timestamp) { }
}

public class UserKickedEvent : UserEvent
{
    protected UserKickedEvent() { }

    public UserKickedEvent(long id, Guild guild, User user, User actor, DateTime timestamp)
        : base(id, guild, user, actor, timestamp) { }
}

public class UserLeaveEvent : UserSelfEvent
{
    protected UserLeaveEvent() { }

    public UserLeaveEvent(long id, Guild guild, User user, DateTime timestamp)
        : base(id, guild, user, timestamp) { }
}

public class UserJoinEvent : UserSelfEvent
{
    protected UserJoinEvent() { }

    public UserJoinEvent(long id, Guild guild, User user, DateTime timestamp)
        : base(id, guild, user, timestamp) { }
}

public class CreateRoleEvent : RoleEvent
{
    protected CreateRoleEvent() { }

    public CreateRoleEvent(long id, Guild guild, GuildRole role, User actor, DateTime timestamp)
        : base(id, guild, role, actor, timestamp) { }
}

public class RemoveRoleEvent : RoleEvent
{
    protected RemoveRoleEvent() { }

    public RemoveRoleEvent(long id, Guild guild, GuildRole role, User actor, DateTime timestamp)
        : base(id, guild, role, actor, timestamp) { }
}

public class AssignRoleEvent : SetRoleEvent
{
    protected AssignRoleEvent() { }

    public AssignRoleEvent(
        long id,
        Guild guild,
        GuildRole role,
        User user,
        User actor,
        DateTime timestamp
    )
        : base(id, guild, role, user, actor, timestamp) { }
}

public class UnassignRoleEvent : SetRoleEvent
{
    protected UnassignRoleEvent() { }

    public UnassignRoleEvent(
        long id,
        Guild guild,
        GuildRole role,
        User user,
        User actor,
        DateTime timestamp
    )
        : base(id, guild, role, user, actor, timestamp) { }
}


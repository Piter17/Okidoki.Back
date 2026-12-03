using LiteBus.Messaging.Abstractions;

namespace Okidoki.App.Infrastructure.Audit;

public static class AuditCategories
{
    public const string Account = "account";
    public const string Chat = "chat";
    public const string Guild = "guild";
    public const string Security = "security";
    public const string Social = "social";
}

public static class AuditTargets
{
    public const string Channel = "channel";
    public const string Guild = "guild";
    public const string GuildMember = "guild-member";
    public const string Message = "message";
    public const string Role = "role";
    public const string RoleMember = "role-member";
    public const string User = "user";
}

public static class AuditDeclarations
{
    public static AuditedDeclaration Audited(string action, string category, string? targetKind = null) =>
        AuditDeclaration.Audited(action) with { Category = category, TargetKind = targetKind };

    public static AuditedDeclaration Audited<TMessage>(
        string action,
        string category,
        string targetKind,
        Func<TMessage, object?> target
    ) =>
        Audited(action, category, targetKind)
            .WithTargetFrom<TMessage>(message => target(message)?.ToString()!);

    public static AuditedDeclaration Guild<TMessage>(string action)
        where TMessage : IGuildAdministrativeOperation =>
        Audited<TMessage>(action, AuditCategories.Guild, AuditTargets.Guild, x => x.GuildId);

    public static AuditedDeclaration Role<TMessage>(string action)
        where TMessage : IGuildRoleOperation =>
        Audited<TMessage>(action, AuditCategories.Guild, AuditTargets.Role, x => x.RoleId);

    public static AuditedDeclaration Message<TMessage>(string action)
        where TMessage : IGuildMessageOperation =>
        Audited<TMessage>(action, AuditCategories.Chat, AuditTargets.Message, x => x.MessageId);

    /// <summary>Identifies a pair resource, such as a membership, as "{parent}:{child}".</summary>
    public static string Pair(long parent, long child) => $"{parent}:{child}";
}

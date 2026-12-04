using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;
using Okidoki.Domain.Authorization;

namespace Okidoki.App.Infrastructure.Base;

public interface IGuildChannelOperation
{
    long ChannelId { get; }
}

public interface IGuildMessageOperation : IGuildChannelOperation
{
    long MessageId { get; }
}

public interface IGuildAdministrativeOperation
{
    long GuildId { get; }
}

public interface IGuildRoleOperation
{
    long RoleId { get; }
}

public interface IChannelQuery : IQuery, IGuildChannelOperation;

public interface IChannelQuery<T> : IQuery<T>, IChannelQuery;

public interface IChannelCommand : ICommand, IGuildChannelOperation;

public interface IChannelCommand<T> : ICommand<T>, IChannelCommand;

public interface IGuildQuery : IQuery, IGuildAdministrativeOperation;

public interface IGuildQuery<T> : IQuery<T>, IGuildQuery;

public interface IGuildCommand : ICommand, IGuildAdministrativeOperation;

public interface IGuildCommand<T> : ICommand<T>, IGuildCommand;

public interface IGuildRoleCommand : ICommand, IGuildRoleOperation;

public interface IGuildRoleCommand<T> : ICommand<T>, IGuildRoleCommand;

public interface IValidatableCommand : ICommand
{
    Task<Validity> ValidateAsync(CancellationToken cancellationToken = default);
}

public sealed class CommandValidator<TCommand> : ICommandValidator<TCommand>
    where TCommand : IValidatableCommand
{
    public Task<Validity> ValidateAsync(
        TCommand command,
        CancellationToken cancellationToken = default
    ) => command.ValidateAsync(cancellationToken);
}

[AttributeUsage(AttributeTargets.Class)]
public class RequiresPermissionAttribute(GuildPermissions permissions) : Attribute
{
    public GuildPermissions Permissions = permissions;
}

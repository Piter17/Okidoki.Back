
using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Okidoki.Domain.Authorization;

namespace Okidoki.App.Infrastructure.Base;

public interface IGuildOperation
{
    long ChannelId {get;}
}

public interface IChannelQuery : IQuery, IGuildOperation;
public interface IChannelQuery<T> : IQuery<T>, IChannelQuery;

public interface IChannelCommand : ICommand, IGuildOperation;
public interface IChannelCommand<T> : ICommand<T>, IChannelCommand;
public interface IGuildQuery : IQuery, IGuildOperation;

public interface IGuildQuery<T> : IQuery<T>, IGuildQuery;



[AttributeUsage(AttributeTargets.Class)]
public class RequiresPermissionAttribute(Permissions permissions) : Attribute
{
    public Permissions Permissions = permissions;
}
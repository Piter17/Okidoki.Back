using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;

namespace Okidoki.App.Infrastructure.Guards;

[HandlerPriority(10)]
public sealed class GuildChannelMutationGuard(IGuildRepository guilds, IExecutionContext execution)
    : ICommandGuard<RemoveGuildChannelCommand>, ICommandGuard<CreateGuildChannelCommand>
{
    public async Task<Verdict> DecideAsync(RemoveGuildChannelCommand command, CancellationToken cancellationToken = default)
    {
        var channel = await guilds.GetChannelAsync(command.GuildId, command.ChannelId, cancellationToken);
        if (channel is null)
            return Verdict.Deny("Channel not found in this guild.");

        execution.Data.Set(channel);
        return Verdict.Allow;
    }

    public async Task<Verdict> DecideAsync(CreateGuildChannelCommand command, CancellationToken cancellationToken = default)
    {
        var guild = await guilds.GetByIdAsync(command.GuildId, cancellationToken);
        if (guild is null)
            return Verdict.Deny("Guild not found.");

        execution.Data.Set(guild);
        return Verdict.Allow;
    }
}

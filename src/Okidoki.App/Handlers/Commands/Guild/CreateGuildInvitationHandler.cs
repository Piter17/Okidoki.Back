using IdGen;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class CreateGuildInvitationHandler(
    IGuildRepository guildRepository,
    IGuildInvitationRepository invitations,
    IUserRepository userRepository,
    IIdGenerator<long> idGenerator,
    ISecureStringGenerator secureStringGenerator,
    IUserContext userContext) : ICommandHandler<CreateGuildInvitationCommand, GuildInvitationDto>
{
    public async Task<GuildInvitationDto> HandleAsync(CreateGuildInvitationCommand command, CancellationToken cancellationToken = default)
    {
        var guild = await guildRepository.GetByIdAsync(command.GuildId, cancellationToken)
            ?? throw new InvalidOperationException($"Guild {command.GuildId} not found.");
        var invitation = new GuildInvitation
        {
            Id = idGenerator.CreateId(),
            GuildId = command.GuildId,
            Guild = guild,
            CreatedById = userContext.UserId,
            ValidUntil = command.ValidUntil,
            MaxUses = command.MaxUses,
            Code = secureStringGenerator.GenerateInvitationCode(),
            CreatedBy = await userRepository.GetUserAsync(userContext.UserId, cancellationToken)
                ?? throw new InvalidOperationException($"User {userContext.UserId} not found."),
        };
        guild.Invitations ??= [];
        guild.Invitations.Add(invitation);
        await invitations.AddInvitationAsync(invitation, cancellationToken);
        return GuildMapper.ToDto(invitation);
    }
}

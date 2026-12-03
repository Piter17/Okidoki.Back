using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

[HandlerPriority(HandlerPriorities.UnitOfWork + 1)]
public sealed class UpdateGuildProfileHandler(
    IGuildRepository guildRepository,
    IImageStorageService imageStorage,
    IRealTimeNotifier realTimeNotifier)
    : ICommandHandler<UpdateGuildNameCommand, GuildProfileDto?>,
      ICommandHandler<UpdateGuildImageCommand, GuildProfileDto?>,
      ICommandCompletionHandler<UpdateGuildNameCommand, GuildProfileDto?>,
      ICommandCompletionHandler<UpdateGuildImageCommand, GuildProfileDto?>
{
    public async Task<GuildProfileDto?> HandleAsync(UpdateGuildNameCommand command, CancellationToken cancellationToken = default)
    {
        var profile = await guildRepository.GetProfileAsync(command.GuildId, cancellationToken);
        if (profile is null)
            return null;

        profile.Name = command.Name.Trim();
        return GuildMapper.ToDto(profile);
    }

    public async Task<GuildProfileDto?> HandleAsync(UpdateGuildImageCommand command, CancellationToken cancellationToken = default)
    {
        var profile = await guildRepository.GetProfileAsync(command.GuildId, cancellationToken);
        if (profile is null)
            return null;

        var result = await imageStorage.UploadGuildImageAsync(
            command.GuildId, command.Image, command.FileName, command.ContentType, cancellationToken);
        if (!result.Success || result.ResourceUri is null)
            throw new InvalidOperationException("Guild image upload failed.", result.Error);

        profile.Image = result.ResourceUri.ToString();
        return GuildMapper.ToDto(profile);
    }

    public Task HandleCompletionAsync(
        MessageCompletionContext<UpdateGuildNameCommand, GuildProfileDto?> context,
        CancellationToken cancellationToken) =>
        NotifyCompletedAsync(context.Outcome, context.Message.GuildId, cancellationToken);

    public Task HandleCompletionAsync(
        MessageCompletionContext<UpdateGuildImageCommand, GuildProfileDto?> context,
        CancellationToken cancellationToken) =>
        NotifyCompletedAsync(context.Outcome, context.Message.GuildId, cancellationToken);

    private async Task NotifyCompletedAsync(
        MediationOutcome outcome, long guildId, CancellationToken cancellationToken)
    {
        if (outcome != MediationOutcome.Succeeded)
            return;

        var profile = await guildRepository.GetProfileAsync(guildId, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Guild {guildId} was not found while publishing its profile update.");
        await realTimeNotifier.GuildProfileChangedAsync(guildId, profile, cancellationToken);
    }
}

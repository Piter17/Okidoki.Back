using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class UpdateGuildProfileHandler(
    IGuildRepository guildRepository,
    IImageStorageService imageStorage,
    IRealTimeNotifier realTimeNotifier)
    : ICommandHandler<UpdateGuildNameCommand, GuildProfileDto?>,
      ICommandHandler<UpdateGuildImageCommand, GuildProfileDto?>
{
    public async Task<GuildProfileDto?> HandleAsync(UpdateGuildNameCommand command, CancellationToken cancellationToken = default)
    {
        var profile = await guildRepository.GetProfileAsync(command.GuildId, cancellationToken);
        if (profile is null)
            return null;

        profile.Name = command.Name.Trim();
        await guildRepository.UpdateProfileAsync(profile, cancellationToken);
        await realTimeNotifier.GuildProfileChangedAsync(command.GuildId, profile, cancellationToken);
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
        await guildRepository.UpdateProfileAsync(profile, cancellationToken);
        await realTimeNotifier.GuildProfileChangedAsync(command.GuildId, profile, cancellationToken);
        return GuildMapper.ToDto(profile);
    }
}

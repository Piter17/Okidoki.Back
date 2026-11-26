using IdGen;
using Microsoft.Extensions.Logging;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;
using Okidoki.App.Services;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class CreateGuildHandler(
    IGuildRepository guildRepository,
    IUserRepository userRepository,
    IIdGenerator<long> idGenerator,
    IImageStorageService imageStorage,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier,
    IUserContext userContext,
    ILogger<CreateGuildHandler> logger) : ICommandHandler<CreateGuildCommand, GuildDto>
{
    public async Task<GuildDto> HandleAsync(CreateGuildCommand command, CancellationToken cancellationToken = default)
    {
        var ownerId = userContext.UserId;
        var owner = await userRepository.GetUserAsync(ownerId, cancellationToken)
            ?? throw new InvalidOperationException($"User {ownerId} not found.");
        var guildId = idGenerator.CreateId();
        string? imageResourceUri = null;
        if (command.Image is not null)
        {
            var upload = await imageStorage.UploadGuildImageAsync(
                guildId, command.Image, command.FileName ?? "image", command.ContentType, cancellationToken);
            if (!upload.Success || upload.ResourceUri is null)
                throw new InvalidOperationException("Guild image upload failed.", upload.Error);
            imageResourceUri = upload.ResourceUri.ToString();
        }

        try
        {
            var mainChannelId = idGenerator.CreateId();
            var everyoneRole = new GuildRole
            {
                Id = idGenerator.CreateId(),
                GuildId = guildId,
                Name = GuildRole.EveryoneRoleName,
                IsEveryone = true,
                Permissions = GuildPermissions.ReadContent | GuildPermissions.SendMessages | GuildPermissions.SendAttachments,
                Color = 0x50ffffff,
                UsersMembership = [],
            };
            var profile = new GuildProfile { Id = guildId, Name = command.Name, Image = imageResourceUri };
            var mainChannel = new GuildChannel
            {
                Id = mainChannelId,
                GuildId = guildId,
                Name = "Tekstowy",
                OrderNumber = 0,
                Type = ChannelType.Text,
                Messages = [],
            };
            var voiceChannel = new GuildChannel
            {
                Id = idGenerator.CreateId(),
                GuildId = guildId,
                Name = "Głosowy",
                OrderNumber = 1,
                Type = ChannelType.Voice,
                Messages = [],
            };
            var guild = new Okidoki.Domain.Entities.Guild
            {
                Id = guildId,
                GuildProfileId = guildId,
                GuildProfile = profile,
                MainChannelId = mainChannelId,
                OwnerId = ownerId,
                Owner = owner,
                Roles = [everyoneRole],
                Channels = [mainChannel, voiceChannel],
                Invitations = [],
                GuildUsers = [],
                ChannelGroups = [],
            };
            var member = new GuildMembership
            {
                GuildId = guildId,
                Guild = guild,
                UserId = ownerId,
                User = owner,
                Roles = [],
            };
            guild.GuildUsers.Add(member);
            owner.GuildMemberships ??= [];
            owner.GuildMemberships.Add(member);

            await guildRepository.AddAsync(guild, cancellationToken);
            await onlineCache.InitGuildAsync(new GuildCacheEntry(
                guild.Id,
                [.. guild.GuildUsers.Select(x => x.UserId)],
                guild.Roles.ToDictionary(x => x.Id, x => new GuildRoleCacheEntry(x)),
                [.. guild.Channels.Select(x => x.Id)]));
            onlineCache.AddUserToGuild(guild.Id, ownerId);
            await realTimeNotifier.JoinGuildAsync(ownerId, guild, cancellationToken);
            return GuildMapper.ToDto(guild);
        }
        catch
        {
            if (imageResourceUri is not null)
            {
                try
                {
                    await imageStorage.DeleteAsync(imageResourceUri, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Failed to clean up image for guild {GuildId}.", guildId);
                }
            }
            throw;
        }
    }
}

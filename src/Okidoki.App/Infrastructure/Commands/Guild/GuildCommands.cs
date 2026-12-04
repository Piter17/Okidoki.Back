using LiteBus.Messaging.Abstractions;

namespace Okidoki.App.Infrastructure.Commands.Guild;

public sealed record CreateGuildCommand(
    string Name,
    Stream? Image,
    string? FileName,
    string? ContentType,
    long? ImageLength = null
) : ICommand<GuildDto>, IValidatableCommand
{
    public Task<Validity> ValidateAsync(CancellationToken cancellationToken = default)
    {
        var failures = new List<ValidationFailure>();
        if (string.IsNullOrWhiteSpace(Name))
            failures.Add(new ValidationFailure("Guild name is required.", nameof(Name)));
        var imageFailure = ImageValidation.Validate(
            Image,
            ImageLength,
            nameof(Image),
            required: false
        );
        if (imageFailure is { } failure)
            failures.Add(failure);
        return Task.FromResult(Validity.Invalid(failures));
    }
}

public sealed record AcceptGuildInvitationCommand(string InvitationCode) : ICommand<GuildDto?>;

[RequiresPermission(GuildPermissions.None)]
public sealed record LeaveGuildCommand(long GuildId) : IGuildCommand<bool>;

[RequiresPermission(GuildPermissions.CreateInvitation)]
public sealed record CreateGuildInvitationCommand(long GuildId, DateTime? ValidUntil, int? MaxUses)
    : IGuildCommand<GuildInvitationDto>;

[RequiresPermission(GuildPermissions.KickUser)]
public sealed record KickGuildUserCommand(long GuildId, long UserId) : IGuildCommand<bool>;

[RequiresPermission(GuildPermissions.CreateChannels)]
public sealed record CreateGuildChannelCommand(
    long GuildId,
    long? GroupId,
    string Name,
    ChannelType Type
) : IGuildCommand<GuildChannelDto>;

[RequiresPermission(GuildPermissions.RemoveChannels)]
public sealed record RemoveGuildChannelCommand(long GuildId, long ChannelId) : IGuildCommand<bool>;

[RequiresPermission(GuildPermissions.Admin)]
public sealed record CreateGuildRoleCommand(long GuildId, string Name, GuildPermissions Permissions)
    : IGuildCommand<GuildRoleDto>,
        IValidatableCommand
{
    public Task<Validity> ValidateAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(Name))
            return Task.FromResult(Validity.Invalid("Role name is required.", nameof(Name)));
        if (
            string.Equals(
                Name.Trim(),
                GuildRole.EveryoneRoleName,
                StringComparison.OrdinalIgnoreCase
            )
        )
            return Task.FromResult(
                Validity.Invalid("The everyone role name is reserved.", nameof(Name))
            );
        return Task.FromResult(Validity.Valid);
    }
}

[RequiresPermission(GuildPermissions.Admin)]
public sealed record RemoveGuildRoleCommand(long RoleId) : IGuildRoleCommand<bool>;

[RequiresPermission(GuildPermissions.Admin)]
public sealed record AssignGuildRoleCommand(long RoleId, long UserId) : IGuildRoleCommand<bool>;

[RequiresPermission(GuildPermissions.Admin)]
public sealed record UnassignGuildRoleCommand(long RoleId, long UserId) : IGuildRoleCommand<bool>;

[RequiresPermission(GuildPermissions.Admin)]
public sealed record MoveGuildRoleCommand(long RoleId, long? BelowRoleId) : IGuildRoleCommand<bool>;

[RequiresPermission(GuildPermissions.ManageProfile)]
public sealed record UpdateGuildNameCommand(long GuildId, string Name)
    : IGuildCommand<GuildProfileDto?>;

[RequiresPermission(GuildPermissions.ManageProfile)]
public sealed record UpdateGuildImageCommand(
    long GuildId,
    Stream Image,
    string FileName,
    string? ContentType,
    long? ImageLength = null
) : IGuildCommand<GuildProfileDto?>, IValidatableCommand
{
    public Task<Validity> ValidateAsync(CancellationToken cancellationToken = default)
    {
        var failure = ImageValidation.Validate(Image, ImageLength, nameof(Image), required: true);
        return Task.FromResult(failure is { } value ? Validity.Invalid(value) : Validity.Valid);
    }
}


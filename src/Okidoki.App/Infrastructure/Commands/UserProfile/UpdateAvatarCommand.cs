using LiteBus.Messaging.Abstractions;

namespace Okidoki.App.Infrastructure.Commands.UserProfile;

public sealed record UpdateAvatarCommand(
    Stream Image,
    string FileName,
    string? ContentType,
    long? ImageLength = null) : ICommand<UserProfileDto?>, IValidatableCommand
{
    public Task<Validity> ValidateAsync(CancellationToken cancellationToken = default)
    {
        var failure = ImageValidation.Validate(Image, ImageLength, nameof(Image), required: true);
        return Task.FromResult(failure is { } value ? Validity.Invalid(value) : Validity.Valid);
    }
}

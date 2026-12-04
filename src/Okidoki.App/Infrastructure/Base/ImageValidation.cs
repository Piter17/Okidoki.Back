using LiteBus.Messaging.Abstractions;

namespace Okidoki.App.Infrastructure.Base;

internal static class ImageValidation
{
    public static ValidationFailure? Validate(Stream? image, long? length, string member, bool required)
    {
        if (image is null)
            return required ? new ValidationFailure("A non-empty image file is required.", member) : null;
        if (length is < 0)
            return new ValidationFailure("Image length cannot be negative.", member);
        if (length is null && !image.CanSeek)
            return new ValidationFailure("Image length is required for a non-seekable stream.", member);
        return length == 0 || (image.CanSeek && image.Length == 0)
            ? new ValidationFailure("A non-empty image file is required.", member)
            : null;
    }
}

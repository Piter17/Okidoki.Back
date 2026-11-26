using Amazon.S3;
using Amazon.S3.Model;
using IdGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;

namespace Okidoki.Infrastructure.Storage;

public sealed class R2ImageStorageService(
    IAmazonS3 client,
    IOptions<R2StorageOptions> options,
    IIdGenerator<long> idGenerator,
    ILogger<R2ImageStorageService> logger) : IImageStorageService, IImageStorageSecureService
{
    public Task<ImageUploadResult> UploadUserAvatarAsync(
        long userId, Stream content, string fileName, string? contentType, CancellationToken cancellationToken = default)
        => UploadAsync("user-data", userId, content, fileName, contentType, cancellationToken);

    public Task<ImageUploadResult> UploadGuildImageAsync(
        long guildId, Stream content, string fileName, string? contentType, CancellationToken cancellationToken = default)
        => UploadAsync("guild-content", guildId, content, fileName, contentType, cancellationToken);

    public async Task DeleteAsync(string resourceName, CancellationToken cancellationToken = default)
    {
        var key = GetObjectKey(resourceName);
        await client.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = options.Value.BucketName,
            Key = key
        }, cancellationToken);
    }

    public Uri GetReadUri(string resourceName, TimeSpan lifetime)
    {
        if (lifetime < TimeSpan.FromSeconds(1) || lifetime > TimeSpan.FromDays(7))
            throw new ArgumentOutOfRangeException(nameof(lifetime), "R2 signed URLs must expire within 1 second to 7 days.");

        var key = GetObjectKey(resourceName);
        return new Uri(client.GetPreSignedURL(new GetPreSignedUrlRequest
        {

            BucketName = options.Value.BucketName,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime)
        }));
    }

    private async Task<ImageUploadResult> UploadAsync(
        string prefix, long ownerId, Stream content, string fileName, string? contentType, CancellationToken cancellationToken)
    {
        try
        {
            var key = $"{prefix}/{ownerId}/{idGenerator.CreateId()}{Path.GetExtension(fileName).ToLowerInvariant()}";
            if (content.CanSeek)
                await PutAsync(key, content, contentType, cancellationToken);
            else
            {
                var tempPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
                var fileOptions = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                    BufferSize = 81920,
                    Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
                };
                if (!OperatingSystem.IsWindows())
                    fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                await using var buffered = new FileStream(tempPath, fileOptions);
                await content.CopyToAsync(buffered, cancellationToken);
                buffered.Position = 0;
                await PutAsync(key, buffered, contentType, cancellationToken);
            }

            var escapedKey = string.Join("/", key.Split('/').Select(Uri.EscapeDataString));
            var uri = new Uri(options.Value.GetEndpoint(), $"{options.Value.BucketName}/{escapedKey}");
            return new ImageUploadResult(true, uri);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unable to upload image to R2 bucket {BucketName}.", options.Value.BucketName);
            return new ImageUploadResult(false, Error: exception);
        }
    }

    private async Task PutAsync(string key, Stream content, string? contentType, CancellationToken cancellationToken)
    {
        var request = new PutObjectRequest
        {
            BucketName = options.Value.BucketName,
            Key = key,
            InputStream = content,
            AutoCloseStream = false,
            AutoResetStreamPosition = false,
            DisablePayloadSigning = true,
            DisableDefaultChecksumValidation = true
        };
        if (!string.IsNullOrWhiteSpace(contentType))
            request.ContentType = contentType;

        await client.PutObjectAsync(request, cancellationToken);
    }

    private string GetObjectKey(string resourceName)
    {
        var endpoint = options.Value.GetEndpoint();
        if (!Uri.TryCreate(resourceName, UriKind.Absolute, out var uri)
            || uri.Scheme != endpoint.Scheme
            || uri.Authority != endpoint.Authority
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("Resource must be an unsigned URL on the configured R2 endpoint.", nameof(resourceName));

        var prefix = $"/{options.Value.BucketName}/";
        if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal) || uri.AbsolutePath.Length == prefix.Length)
            throw new ArgumentException("Resource must belong to the configured R2 bucket.", nameof(resourceName));

        return Uri.UnescapeDataString(uri.AbsolutePath[prefix.Length..]);
    }
}


using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Okidoki.App.Interfaces.Services;

namespace Okidoki.Api.Tests;

public sealed class AvatarIntegrationTests(ApiWebApplicationFactory factory)
    : IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task RegisteredUserCanSetAndReplaceAvatar()
    {
        var token = TestContext.Current.CancellationToken;
        var storage = new TestImageStorage();
        await using var avatarFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IImageStorageService>();
                services.RemoveAll<IImageStorageSecureService>();
                services.AddSingleton<IImageStorageService>(storage);
                services.AddSingleton<IImageStorageSecureService>(storage);
            }));
        using var client = avatarFactory.CreateClient();

        using var registration = await client.PostAsJsonAsync("/api/auth/registerAnonymus",
            new { profileName = "avatar-user", guildInvitationCode = (string?)null }, token);
        registration.StatusCode.Should().Be(HttpStatusCode.OK);
        using var registrationJson = JsonDocument.Parse(await registration.Content.ReadAsStringAsync(token));
        var accessToken = registrationJson.RootElement.GetProperty("accessToken").GetString();
        accessToken.Should().NotBeNullOrEmpty();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var firstImage = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "images", "kitten-orange.png"), token);
        var secondImage = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "images", "kitten-gray.png"), token);
        var firstUrl = await UploadAvatarAsync(client, firstImage, "kitten-orange.png", token);
        storage.Images[firstUrl].Should().Equal(firstImage);
        (await GetAvatarAsync(client, token)).Should().Be(firstUrl);

        var secondUrl = await UploadAvatarAsync(client, secondImage, "kitten-gray.png", token);
        secondUrl.Should().NotBe(firstUrl);
        storage.Images[secondUrl].Should().Equal(secondImage);
        (await GetAvatarAsync(client, token)).Should().Be(secondUrl);
    }

    private static async Task<string> UploadAvatarAsync(HttpClient client, byte[] image, string fileName, CancellationToken token)
    {
        using var form = new MultipartFormDataContent();
        using var content = new ByteArrayContent(image);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "avatar", fileName);
        using var response = await client.PatchAsync("/api/userprofile/SetAvatar", form, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var url = json.RootElement.GetProperty("profilePicture").GetString();
        url.Should().NotBeNullOrEmpty();
        return url!;
    }

    private static async Task<string?> GetAvatarAsync(HttpClient client, CancellationToken token)
    {
        using var response = await client.GetAsync("/api/userprofile/GetUserProfile", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        return json.RootElement.GetProperty("profilePicture").GetString();
    }

    private sealed class TestImageStorage : IImageStorageService, IImageStorageSecureService
    {
        public ConcurrentDictionary<string, byte[]> Images { get; } = new();

        public async Task<ImageUploadResult> UploadUserAvatarAsync(
            long userId, Stream content, string fileName, string? contentType, CancellationToken cancellationToken = default)
        {
            contentType.Should().Be("image/png");
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var uri = new Uri($"https://images.example.test/user-data/{userId}/{Guid.NewGuid():N}.png");
            Images[uri.ToString()] = buffer.ToArray();
            return new ImageUploadResult(true, uri);
        }

        public Task<ImageUploadResult> UploadGuildImageAsync(
            long guildId, Stream content, string fileName, string? contentType, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task DeleteAsync(string resourceName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Uri GetReadUri(string resourceName, TimeSpan lifetime) => new(resourceName);
    }
}

using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Okidoki.App.Interfaces.Services;
using Okidoki.Client.Model;

namespace Okidoki.Api.Tests.Tests.Integration.Messaging;

[Collection(SqlIntegrationCollection.Name)]
public sealed class AvatarIntegrationTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output
) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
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
            })
        );
        using var api = ApiClientSession.Create(avatarFactory);
        var registration = await api.Auth.RegisterAsync(
            new AnonymusRegistrationRequest("avatar-user"),
            token
        );
        registration.IsSuccessStatusCode.Should().BeTrue();
        using var user = await UserClient.CreateAsync(avatarFactory, registration.Ok()!);

        var img1 = Path.Combine(
            AppContext.BaseDirectory,
            "Assets",
            "Images",
            "kitten-orange.png"
        );
        var img2 = Path.Combine(AppContext.BaseDirectory, "Assets", "Images", "kitten-gray.png");

        using var firstStream = File.OpenRead(img1);
        using var secondStream = File.OpenRead(img2);

        var firstImage = File.ReadAllBytes(img1);
        var secondImage = File.ReadAllBytes(img2);

        await user.Profile.UploadAvatar(firstStream, "kitten-orange.png", "image/png", token);
        storage.Images.Should().ContainSingle();
        storage.Images.Values.Single().Should().Equal(firstImage);
        var profile = await user.Profile.Get(token);
        profile.ProfilePicture.Should().NotBeNullOrEmpty();

        await user.Profile.UploadAvatar(secondStream, "kitten-gray.png", "image/png", token);
        storage.Images.Should().HaveCount(2);
        storage.Images.Values.Should().Contain(value => value.SequenceEqual(secondImage));
        profile = await user.Profile.Get(token);
        profile.ProfilePicture.Should().NotBeNullOrEmpty();
    }

    private sealed class TestImageStorage : IImageStorageService, IImageStorageSecureService
    {
        public ConcurrentDictionary<string, byte[]> Images { get; } = new();

        public async Task<ImageUploadResult> UploadUserAvatarAsync(
            long userId,
            Stream content,
            string fileName,
            string? contentType,
            CancellationToken cancellationToken = default
        )
        {
            contentType.Should().Be("image/png");
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var uri = new Uri(
                $"https://images.example.test/user-data/{userId}/{Guid.NewGuid():N}.png"
            );
            Images[uri.ToString()] = buffer.ToArray();
            return new ImageUploadResult(true, uri);
        }

        public Task<ImageUploadResult> UploadGuildImageAsync(
            long guildId,
            Stream content,
            string fileName,
            string? contentType,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task DeleteAsync(
            string resourceName,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Uri GetReadUri(string resourceName, TimeSpan lifetime) => new(resourceName);
    }
}

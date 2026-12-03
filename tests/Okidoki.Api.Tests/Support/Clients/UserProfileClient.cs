using System.Net;
using Okidoki.Client.Client;
using Okidoki.Client.Model;

namespace Okidoki.Api.Tests.Support.Clients;

public sealed class UserProfileClient(ApiClientSession api)
{
    public async Task UploadAvatar(
        Stream stream,
        string fileName,
        string contentType,
        CancellationToken cancellationToken = default
    )
    {
        var result = await api.Profiles.UpdateAvatarAsync(
            new(new FileParameter(stream, fileName, contentType)),
            cancellationToken
        );
        result.IsOk.Should().BeTrue();
    }

    public async Task<UserProfileDto> Get(CancellationToken cancellationToken = default)
    {
        var result = await api.Profiles.GetAsync(cancellationToken);
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = result.Ok();
        profile.Should().NotBeNull();
        return profile;
    }
}

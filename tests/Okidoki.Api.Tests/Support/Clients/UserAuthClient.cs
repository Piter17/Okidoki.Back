using System.Net;
using Okidoki.Client.Model;

namespace Okidoki.Api.Tests.Support.Clients;

public sealed class UserAuthClient(ApiClientSession api)
{
    public async Task AddCredentials(
        string email,
        string password,
        CancellationToken cancellationToken = default
    )
    {
        var result = await api.Auth.AddCredentialsAsync(
            new AddCredentialsRequest(email, password),
            cancellationToken
        );

        result.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}

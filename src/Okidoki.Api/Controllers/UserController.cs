using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Okidoki.App.Infrastructure.Commands.Account;
using Okidoki.App.Infrastructure.Queries.Account;

namespace Okidoki.Api.Controllers;

public class UserController(
    ICommandMediator commands,
    IQueryMediator queries
) : BaseController
{
    [HttpGet()]
    public async Task<Results<Ok<IdentityDto>, NotFound>> GetMe(
        CancellationToken cancellationToken
    )
    {
        var identity = await queries.QueryAsync(
            new GetCurrentIdentityQuery(),
            cancellationToken
        );
        return identity is null ? TypedResults.NotFound() : TypedResults.Ok(identity);
    }


    [HttpPatch("SetUserName")]
    public async Task<Results<NoContent, NotFound>> UpdateUsername(
        [FromQuery] string username,
        CancellationToken cancellationToken)
    {
        return await commands.SendAsync(
            new UpdateUsernameCommand(username),
            cancellationToken
        )
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }
}
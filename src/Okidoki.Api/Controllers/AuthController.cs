using LiteBus.Commands.Abstractions;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Okidoki.Api.Services;

namespace Okidoki.Api.Controllers;

[ApiController]
[Route(ControllerRoute)]
public sealed class AuthController(AuthOperations operations, ICommandMediator commands) : ControllerBase
{
    public const string ControllerRoute = "api/auth";

    [AllowAnonymous]
    [HttpGet("registerOptions")]
    public Task<ActionResult<RegisterOptionsDto>> GetRegisterOptions() => operations.GetRegisterOptions();

    [AllowAnonymous]
    [HttpPost("registerUser")]
    public Task<Results<Created<RegisterResponse>, ValidationProblem>> RegisterUser(RegistrationRequest request)
        => commands.SendAsync(new RegisterUserCommand(request), HttpContext.RequestAborted);

    [AllowAnonymous]
    [HttpPost("registerAnonymus")]
    [ProducesResponseType(typeof(AccessTokenResponse), 200)]
    public Task<Results<EmptyHttpResult, ValidationProblem>> Register(AnonymusRegistrationRequest request)
        => commands.SendAsync(new RegisterAnonymousCommand(request), HttpContext.RequestAborted);

    [Authorize]
    [HttpPost("credentials")]
    public Task<Results<NoContent, ValidationProblem>> AddCredentials(AddCredentialsRequest request)
        => commands.SendAsync(new AddCredentialsCommand(request), HttpContext.RequestAborted);
}

using LiteBus.Commands.Abstractions;

namespace Okidoki.Api.Services;

public sealed class AuthCommandHandler(AuthOperations operations)
    : ICommandHandler<RegisterUserCommand, Results<Created<RegisterResponse>, ValidationProblem>>,
        ICommandHandler<RegisterAnonymousCommand, Results<EmptyHttpResult, ValidationProblem>>,
        ICommandHandler<AddCredentialsCommand, Results<NoContent, ValidationProblem>>
{
    public Task<Results<Created<RegisterResponse>, ValidationProblem>> HandleAsync(
        RegisterUserCommand command,
        CancellationToken cancellationToken = default
    ) => operations.RegisterUser(command.Request);

    public Task<Results<EmptyHttpResult, ValidationProblem>> HandleAsync(
        RegisterAnonymousCommand command,
        CancellationToken cancellationToken = default
    ) => operations.Register(command.Request);

    public Task<Results<NoContent, ValidationProblem>> HandleAsync(
        AddCredentialsCommand command,
        CancellationToken cancellationToken = default
    ) => operations.AddCredentials(command.Request);
}


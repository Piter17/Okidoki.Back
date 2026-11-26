using System.ComponentModel.DataAnnotations;
using LiteBus.Messaging.Abstractions;
using LiteBus.Commands.Abstractions;
using Microsoft.AspNetCore.Identity;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Services;

public sealed record RegisterUserCommand(RegistrationRequest Request)
    : ICommand<Results<Created<RegisterResponse>, ValidationProblem>>
{
    public Task<Validity> ValidateAsync(IdentityErrorDescriber errors, CancellationToken cancellationToken = default)
        => EmailValidation.ValidateAsync(Request.Email, errors);
}

public sealed record RegisterAnonymousCommand(AnonymusRegistrationRequest Request)
    : ICommand<Results<EmptyHttpResult, ValidationProblem>>;

public sealed record AddCredentialsCommand(AddCredentialsRequest Request)
    : ICommand<Results<NoContent, ValidationProblem>>
{
    public Task<Validity> ValidateAsync(IdentityErrorDescriber errors, CancellationToken cancellationToken = default)
        => EmailValidation.ValidateAsync(Request.Email, errors);
}

public sealed class AuthCommandValidator(UserManager<Identity> users)
    : ICommandValidator<RegisterUserCommand>, ICommandValidator<AddCredentialsCommand>
{
    public Task<Validity> ValidateAsync(RegisterUserCommand command, CancellationToken cancellationToken = default)
        => command.ValidateAsync(users.ErrorDescriber, cancellationToken);

    public Task<Validity> ValidateAsync(AddCredentialsCommand command, CancellationToken cancellationToken = default)
        => command.ValidateAsync(users.ErrorDescriber, cancellationToken);
}

internal static class EmailValidation
{
    public static Task<Validity> ValidateAsync(string email, IdentityErrorDescriber errors)
    {
        if (!string.IsNullOrEmpty(email) && new EmailAddressAttribute().IsValid(email))
            return Task.FromResult(Validity.Valid);

        var error = errors.InvalidEmail(email);
        return Task.FromResult(Validity.Invalid(error.Description, nameof(email), error.Code));
    }
}

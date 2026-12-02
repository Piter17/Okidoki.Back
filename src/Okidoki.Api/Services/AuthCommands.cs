using System.ComponentModel.DataAnnotations;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using Microsoft.AspNetCore.Identity;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Services;

public sealed record RegisterUserCommand(RegistrationRequest Request)
    : ICommand<Results<Created<RegisterResponse>, ValidationProblem>>
{
    public Task<Validity> ValidateAsync(
        IdentityErrorDescriber errors,
        CancellationToken cancellationToken = default
    ) => EmailValidation.ValidateAsync(Request.Email, errors);
}

public sealed record RegisterAnonymousCommand(AnonymusRegistrationRequest Request)
    : ICommand<Results<EmptyHttpResult, ValidationProblem>>;

public sealed record AddCredentialsCommand(AddCredentialsRequest Request)
    : ICommand<Results<NoContent, ValidationProblem>>
{
    public Task<Validity> ValidateAsync(
        IdentityErrorDescriber errors,
        CancellationToken cancellationToken = default
    ) => EmailValidation.ValidateAsync(Request.Email, errors);
}

public sealed class AuthCommandValidator(
    UserManager<Identity> users,
    IHttpContextAccessor httpContextAccessor
) : ICommandValidator<RegisterUserCommand>, ICommandValidator<AddCredentialsCommand>
{
    public Task<Validity> ValidateAsync(
        RegisterUserCommand command,
        CancellationToken cancellationToken = default
    ) => command.ValidateAsync(users.ErrorDescriber, cancellationToken);

    public async Task<Validity> ValidateAsync(
        AddCredentialsCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var emailValidity = await command.ValidateAsync(users.ErrorDescriber, cancellationToken);
        if (emailValidity.IsInvalid)
            return emailValidity;

        var principal = httpContextAccessor.HttpContext?.User;
        var user = principal is not null ? await users.GetUserAsync(principal) : null;
        if (user is null)
        {
            return Validity.Invalid("The authenticated user could not be found.", "User");
        }

        var candidate = new Identity
        {
            Id = user.Id,
            UserName = command.Request.Email,
            NormalizedUserName = users.NormalizeName(command.Request.Email),
            Email = command.Request.Email,
            NormalizedEmail = users.NormalizeEmail(command.Request.Email),
            EmailConfirmed = user.EmailConfirmed,
            PasswordHash = user.PasswordHash,
            SecurityStamp = user.SecurityStamp,
            ConcurrencyStamp = user.ConcurrencyStamp,
            PhoneNumber = user.PhoneNumber,
            PhoneNumberConfirmed = user.PhoneNumberConfirmed,
            TwoFactorEnabled = user.TwoFactorEnabled,
            LockoutEnd = user.LockoutEnd,
            LockoutEnabled = user.LockoutEnabled,
            AccessFailedCount = user.AccessFailedCount,
            User = user.User,
        };
        var failures = new List<ValidationFailure>();
        foreach (var validator in users.UserValidators)
        {
            var result = await validator.ValidateAsync(users, candidate);
            AddFailures(failures, result);
        }

        foreach (var validator in users.PasswordValidators)
        {
            var result = await validator.ValidateAsync(users, candidate, command.Request.Password);
            AddFailures(failures, result);
        }

        return failures.Count == 0 ? Validity.Valid : Validity.Invalid(failures);
    }

    private static void AddFailures(List<ValidationFailure> failures, IdentityResult result)
    {
        if (result.Succeeded)
            return;

        failures.AddRange(
            result.Errors.Select(error => new ValidationFailure(
                error.Description,
                null,
                error.Code
            ))
        );
    }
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

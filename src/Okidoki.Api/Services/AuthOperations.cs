using System.Diagnostics;
using System.Text.Encodings.Web;
using IdGen;
using LiteBus.Messaging.Abstractions;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Okidoki.Api.Controllers;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;
using Okidoki.Infrastructure.Exceptions;
using LiteBusValidationFailure = LiteBus.Messaging.Abstractions.ValidationFailure;

namespace Okidoki.Api.Services;

public sealed class AuthOperations(
    IIdGenerator<long> _idGenerator,
    UserManager<Identity> _userManager,
    IUserStore<Identity> _userStore,
    SignInManager<Identity> _signInManager,
    IEmailSender<Identity> _emailSender,
    IGuildInvitationService _guildService,
    IUserService _userService,
    LinkGenerator _linkGenerator,
    IOptions<AppOptions> _registerOptions,
    IOptions<IdentityOptions> _identityOptions,
    AppDbContext _dbContext,
    IHttpContextAccessor _httpContextAccessor
)
{
    private HttpContext HttpContext =>
        _httpContextAccessor.HttpContext
        ?? throw new InvalidOperationException("An HTTP context is required for authentication.");
    private const string _confirmEmailRoute = $"{AuthController.ControllerRoute}/confirmEmail";
    private const string _confirmEmailEndpointName = $"MapIdentityApi-{_confirmEmailRoute}";

    private IUserEmailStore<Identity> _emailStore => (IUserEmailStore<Identity>)_userStore;

    public async Task<ActionResult<RegisterOptionsDto>> GetRegisterOptions()
    {
        return new RegisterOptionsDto
        {
            AnonymousRegister = _registerOptions.Value.AnonymousRegisterPolicy,
            Password = _identityOptions.Value.Password,
        };
    }

    // other methods are mapped in .MapIdentityApi<TUser>()
    public async Task<Results<Created<RegisterResponse>, ValidationProblem>> RegisterUser(
        RegistrationRequest request
    )
    {
        if (!_userManager.SupportsUserEmail)
        {
            throw new NotSupportedException(
                "(MapIdentityApi) requires a user store with email support."
            );
        }

        var email = request.Email;

        GuildInvitation? invitation = null;
        if (request.GuildInvitationCode.IsNullOrEmpty() == false)
        {
            invitation = await _guildService.GetInvitationAsync(request.GuildInvitationCode!);
        }

        var userId = _idGenerator.CreateId();
        var userName = await _userService.GetFreeUserNameAsync(request.ProfileName);

        var user = new Identity
        {
            Id = userId,
            User = new User()
            {
                Id = userId,
                Username = userName,
                Nickname = request.ProfileName,
            },
        };
        await _userStore.SetUserNameAsync(user, email, CancellationToken.None);
        await _emailStore.SetEmailAsync(user, email, CancellationToken.None);
        try
        {
            var result = await _userManager.CreateAsync(user, request.Password);

            if (!result.Succeeded)
            {
                return CreateValidationProblem(result);
            }

            if (invitation is not null)
            {
                await _guildService.AcceptInvitationAsync(userId, invitation.Code);
            }

            await SendConfirmationEmailAsync(user, HttpContext, email);

            return TypedResults.Created(
                $"api/auth/users/{userId}",
                new RegisterResponse { UserId = userId, UserName = userName }
            );
        }
        catch (DbUpdateException exception)
            when (exception.IsUniqueConstraintViolation("FK_UserProfiles_Accounts_UserId"))
        {
            return CreateValidationProblem(
                IdentityResult.Failed(
                    new IdentityError
                    {
                        Code = "DuplicateUserName",
                        Description = $"Username `{userName}` is already taken.",
                    }
                )
            );
        }
    }

    public async Task<Results<EmptyHttpResult, ValidationProblem>> Register(
        AnonymusRegistrationRequest request
    )
    {
        var anonymusOptions = _registerOptions.Value.AnonymousRegisterPolicy;
        if (anonymusOptions == AnonymousRegister.Deny)
        {
            return CreateAnonymusValidationProblem();
        }
        GuildInvitation? invitation = null;
        if (request.GuildInvitationCode.IsNullOrEmpty() == false)
        {
            invitation = await _guildService.GetInvitationAsync(request.GuildInvitationCode!);
        }
        if (anonymusOptions == AnonymousRegister.AllowOnInvite && invitation is null)
        {
            return CreateAnonymusValidationProblem();
        }

        var profileName = request.ProfileName.Trim();
        var userId = _idGenerator.CreateId();
        var username = await _userService.GetFreeUserNameAsync(profileName);
        var user = new Identity
        {
            Id = userId,
            User = new User
            {
                Id = userId,
                Username = username,
                Nickname = profileName,
            },
        };
        await _userStore.SetUserNameAsync(user, username, CancellationToken.None);

        try
        {
            var result = await _userManager.CreateAsync(user);
            if (!result.Succeeded)
            {
                return CreateValidationProblem(result);
            }

            if (invitation is not null)
            {
                await _guildService.AcceptInvitationAsync(userId, invitation.Code);
            }

            _signInManager.AuthenticationScheme = IdentityConstants.BearerScheme;
            await _signInManager.SignInAsync(user, isPersistent: false);

            return TypedResults.Empty;
        }
        catch (DbUpdateException exception)
            when (exception.IsUniqueConstraintViolation("FK_UserProfiles_Accounts_UserId"))
        {
            return CreateValidationProblem(
                IdentityResult.Failed(
                    new IdentityError
                    {
                        Code = "DuplicateUserName",
                        Description = $"Username `{request.ProfileName}` is already taken.",
                    }
                )
            );
        }
    }

    public async Task<Results<NoContent, ValidationProblem>> AddCredentials(
        AddCredentialsRequest request
    )
    {
        if (!_userManager.SupportsUserEmail)
        {
            throw new NotSupportedException("This user store does not support email addresses.");
        }

        var user = await _userManager.GetUserAsync(HttpContext.User);
        if (user is null)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["User"] = ["The authenticated user could not be found."],
                }
            );
        }

        await using (
            var transaction = await _dbContext.Database.BeginTransactionAsync(
                HttpContext.RequestAborted
            )
        )
        {
            var usernameResult = await _userManager.SetUserNameAsync(user, request.Email);
            if (!usernameResult.Succeeded)
            {
                await RejectCredentialUpdateAsync(transaction, user, usernameResult);
            }

            var passwordResult = await _userManager.AddPasswordAsync(user, request.Password);
            if (!passwordResult.Succeeded)
            {
                await RejectCredentialUpdateAsync(transaction, user, passwordResult);
            }

            var emailResult = await _userManager.SetEmailAsync(user, request.Email);
            if (!emailResult.Succeeded)
            {
                await RejectCredentialUpdateAsync(transaction, user, emailResult);
            }

            await transaction.CommitAsync(HttpContext.RequestAborted);
        }

        // Email delivery is external and cannot be rolled back with the database.
        await SendConfirmationEmailAsync(user, HttpContext, request.Email);

        return TypedResults.NoContent();
    }

    private async Task RejectCredentialUpdateAsync(
        IDbContextTransaction transaction,
        Identity user,
        IdentityResult result
    )
    {
        await transaction.RollbackAsync(HttpContext.RequestAborted);
        _dbContext.Entry(user).State = EntityState.Detached;
        throw new LiteBusMessageInvalidException(
            typeof(AddCredentialsCommand),
            result
                .Errors.Select(error => new LiteBusValidationFailure(
                    error.Description,
                    null,
                    error.Code
                ))
                .ToList(),
            typeof(AuthOperations)
        );
    }

    private async Task SendConfirmationEmailAsync(
        Identity user,
        HttpContext context,
        string email,
        bool isChange = false
    )
    {
        var code = isChange
            ? await _userManager.GenerateChangeEmailTokenAsync(user, email)
            : await _userManager.GenerateEmailConfirmationTokenAsync(user);
        code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

        var userId = await _userManager.GetUserIdAsync(user);
        var routeValues = new RouteValueDictionary() { ["userId"] = userId, ["code"] = code };

        if (isChange)
        {
            // This is validated by the /confirmEmail endpoint on change.
            routeValues.Add("changedEmail", email);
        }

        var confirmEmailUrl = _linkGenerator.GetUriByName(
            context,
            _confirmEmailEndpointName,
            routeValues
        )
            ?? throw new NotSupportedException(
                $"Could not find endpoint named '{_confirmEmailEndpointName}'."
            );

        await _emailSender.SendConfirmationLinkAsync(
            user,
            email,
            HtmlEncoder.Default.Encode(confirmEmailUrl)
        );
    }

    private static ValidationProblem CreateAnonymusValidationProblem()
    {
        return TypedResults.ValidationProblem(
            new Dictionary<string, string[]>
            {
                ["AnonymusRegisterOff"] = ["AnonymusRegister is currently not available"],
            }
        );
    }

    private static ValidationProblem CreateValidationProblem(IdentityResult result)
    {
        // We expect a single error code and description in the normal case.
        // This could be golfed with GroupBy and ToDictionary, but perf! :P
        Debug.Assert(!result.Succeeded);
        var errorDictionary = new Dictionary<string, string[]>(1);

        foreach (var error in result.Errors)
        {
            string[] newDescriptions;

            if (errorDictionary.TryGetValue(error.Code, out var descriptions))
            {
                newDescriptions = new string[descriptions.Length + 1];
                Array.Copy(descriptions, newDescriptions, descriptions.Length);
                newDescriptions[descriptions.Length] = error.Description;
            }
            else
            {
                newDescriptions = [error.Description];
            }

            errorDictionary[error.Code] = newDescriptions;
        }

        return TypedResults.ValidationProblem(errorDictionary);
    }
}

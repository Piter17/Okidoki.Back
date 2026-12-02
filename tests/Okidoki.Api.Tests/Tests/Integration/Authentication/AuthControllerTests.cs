using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Okidoki.Api.Configuration;
using Okidoki.Api.Extensions;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Client.Client;
using Okidoki.Client.Model;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;
using AnonymousRegisterPolicy = Okidoki.Api.Configuration.AnonymousRegister;
using AuditLogEntry = Okidoki.Domain.Entities.AuditLogEntry;
using AuditLogOutcome = Okidoki.Domain.Entities.AuditLogOutcome;

namespace Okidoki.Api.Tests.Tests.Integration.Authentication;

[Collection(SqlIntegrationCollection.Name)]
public sealed class GuildAdministrationTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output
) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task RemovingChannelUsesBothGuildAndChannelId()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("channel-owner");
        var guild = await owner.Guilds.Create("channel-guild");
        var other = await owner.Guilds.Create("other-channel-guild");
        var channel = await owner.Guilds.CreateChannel(guild.Id, "temporary", token);

        (await owner.Guilds.RemoveChannel(other.Id, channel.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Guilds.RemoveChannel(guild.Id, channel.Id, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await owner.Guilds.RemoveChannel(guild.Id, channel.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdatingGuildNameRequiresManageProfile()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("profile-owner");
        var member = await RegisterAsync("profile-member");
        var outsider = await RegisterAsync("profile-outsider");
        var guild = await owner.Guilds.Create("profile-guild");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
        await member.Guilds.Join(invitation.Code);
        var role = await owner.Guilds.CreateRole(
            guild.Id,
            "profile-manager",
            GuildPermissions.ManageProfile
        );

        (await member.Guilds.UpdateGuildNameStatus(guild.Id, "denied", token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await outsider.Guilds.UpdateGuildNameStatus(guild.Id, "denied", token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Guilds.UpdateGuildNameStatus(guild.Id, "owner-name", token))
            .Should()
            .Be(HttpStatusCode.OK);
        (await owner.Guilds.AssignRoleStatus(role.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Guilds.UpdateGuildNameStatus(guild.Id, "  member-name  ", token))
            .Should()
            .Be(HttpStatusCode.OK);
        (await owner.Guilds.Get(guild.Id)).Name.Should().Be("member-name");
        (await owner.Guilds.UnassignRoleStatus(role.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Guilds.UpdateGuildNameStatus(guild.Id, "denied-again", token))
            .Should()
            .Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AdministratorsManageRolesAndInvitationsButCannotKickTheOwner()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("admin-owner");
        var member = await RegisterAsync("admin-member");
        var target = await RegisterAsync("admin-target");
        var outsider = await RegisterAsync("admin-outsider");
        var guild = await owner.Guilds.Create("admin-guild");
        var otherGuild = await outsider.Guilds.Create("admin-other-guild");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 2);
        await member.Guilds.Join(invitation.Code);
        await target.Guilds.Join(invitation.Code);
        var adminRole = await owner.Guilds.CreateRole(
            guild.Id,
            "admin",
            GuildPermissions.Administrator
        );
        var inviteRole = await owner.Guilds.CreateRole(
            guild.Id,
            "invite",
            GuildPermissions.CreateInvitation
        );
        var otherRole = await outsider.Guilds.CreateRole(
            otherGuild.Id,
            "other",
            GuildPermissions.Administrator
        );

        (await member.Guilds.CreateInvitationStatus(guild.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await outsider.Guilds.CreateInvitationStatus(guild.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Guilds.CreateRoleStatus(guild.Id, GuildPermissions.Administrator, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await outsider.Guilds.CreateRoleStatus(guild.Id, GuildPermissions.Administrator, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Guilds.AssignRoleStatus(adminRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Guilds.UnassignRoleStatus(adminRole.Id, owner.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Guilds.RemoveRoleStatus(adminRole.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);

        (await owner.Guilds.AssignRoleStatus(inviteRole.Id, target.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await target.Guilds.CreateInvitationStatus(guild.Id, token))
            .Should()
            .Be(HttpStatusCode.OK);
        (await target.Guilds.CreateRoleStatus(guild.Id, GuildPermissions.None, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Guilds.AssignRoleStatus(adminRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Guilds.CreateInvitationStatus(guild.Id, token))
            .Should()
            .Be(HttpStatusCode.OK);
        (await member.Guilds.CreateRoleStatus(guild.Id, GuildPermissions.KickUser, token))
            .Should()
            .Be(HttpStatusCode.OK);
        (await member.Guilds.AssignRoleStatus(otherRole.Id, outsider.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Guilds.RemoveRoleStatus(otherRole.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Guilds.UnassignRoleStatus(inviteRole.Id, target.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Guilds.AssignRoleStatus(inviteRole.Id, target.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Guilds.KickUserStatus(guild.Id, owner.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Guilds.KickUserStatus(guild.Id, target.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Guilds.RemoveRoleStatus(inviteRole.Id, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await owner.Guilds.UnassignRoleStatus(adminRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Guilds.CreateRoleStatus(guild.Id, GuildPermissions.None, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
    }
}

[Collection(SqlIntegrationCollection.Name)]
public sealed class AuthControllerTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : BaseIntegrationTest(factory, output),
        IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task InvalidInputReturnsExistingHttpErrorShapes()
    {
        var token = TestContext.Current.CancellationToken;
        using var api = ApiClientSession.Create(Factory);
        var register = await api.Auth.RegisterUserAsync(
            new RegistrationRequest(
                email: "not-an-email",
                password: "valid-password",
                profileName: "invalid-email-registration"
            ),
            token
        );
        register.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        register.BadRequest()!.Errors!["InvalidEmail"].Should().HaveCount(1);

        var validRegister = await api.Auth.RegisterUserAsync(
            new RegistrationRequest(
                email: "valid-email-registration@example.test",
                password: "valid-password",
                profileName: "valid-email-registration"
            ),
            token
        );
        validRegister.StatusCode.Should().Be(HttpStatusCode.Created);

        var user = await RegisterAsync("validation-user");
        var credentials = await user.Api.Auth.AddCredentialsAsync(
            new AddCredentialsRequest("not-an-email", "valid-password"),
            token
        );
        credentials.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        credentials.BadRequest()!.Errors!["InvalidEmail"].Should().HaveCount(1);
        var validCredentials = await user.Api.Auth.AddCredentialsAsync(
            new AddCredentialsRequest("validation-user@example.test", "valid-password"),
            token
        );
        validCredentials.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var guild = await user.Guilds.Create("validation-guild");
        var role = await user.Api.Guilds.CreateRoleAsync(
            guild.Id,
            new CreateGuildRoleRequest(" EVERYONE ", 0),
            token
        );
        role.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        role.RawContent.Should().Be("\"The everyone role name is reserved.\"");

        using var emptyAvatar = new MemoryStream();
        var avatar = await user.Api.Profiles.UpdateAvatarAsync(
            new(new FileParameter(emptyAvatar, "avatar.png", "image/png")),
            token
        );
        avatar.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        avatar.RawContent.Should().Be("\"A non-empty image file is required.\"");
    }

    [Fact]
    public async Task MessageCommandsRequirePermissionMembershipAndTheCorrectAuthorAndChannel()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("message-owner");
        var member = await RegisterAsync("message-member");
        var outsider = await RegisterAsync("message-outsider");
        var guild = await owner.Guilds.Create("message-guild");
        var otherGuild = await member.Guilds.Create("message-other-guild");
        var channel = guild.Channels!.First().Id;
        var otherChannel = otherGuild.Channels!.First().Id;
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
        await member.Guilds.Join(invitation.Code);

        var (status, message) = await member.Channels.SendMessage(channel, "hello", token);
        status.Should().Be(HttpStatusCode.OK);
        message.Should().NotBeNull();
        (await outsider.Channels.SendMessage(channel, "denied", token))
            .Status.Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Channels.EditMessage(channel, message!.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Channels.DeleteMessage(channel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Channels.EditMessage(otherChannel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Channels.DeleteMessage(otherChannel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Channels.EditMessage(channel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.OK);

        await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.None, token);
        (await member.Channels.SendMessage(channel, "denied", token))
            .Status.Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Channels.EditMessage(channel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Channels.DeleteMessage(channel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);

        var sendRole = await owner.Guilds.CreateRole(
            guild.Id,
            "sender",
            GuildPermissions.SendMessages
        );
        (await owner.Guilds.AssignRoleStatus(sendRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Channels.DeleteMessage(channel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await member.Channels.DeleteMessage(channel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await member.Channels.EditMessage(channel, message.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
    }

    [Collection(SqlIntegrationCollection.Name)]
    public sealed class AnonymousRegistrationPolicyTests(
        ApiWebApplicationFactory factory,
        ITestOutputHelper output
    ) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
    {
        [Theory]
        [InlineData(AnonymousRegisterPolicy.Allow)]
        [InlineData(AnonymousRegisterPolicy.AllowOnInvite)]
        public async Task RegistrationRespectsConfiguredPolicy(AnonymousRegisterPolicy policy)
        {
            var token = TestContext.Current.CancellationToken;
            var owner = await RegisterAsync($"policy-owner-{policy}");
            var guild = await owner.Guilds.Create($"policy-guild-{policy}");
            var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
            await using var policyFactory = Factory.WithWebHostBuilder(builder =>
                builder.UseSetting((AppOptions x) => x.AnonymousRegisterPolicy, policy)
            );
            using var api = ApiClientSession.Create(policyFactory);
            policyFactory
                .Services.GetRequiredService<IOptions<AppOptions>>()
                .Value.AnonymousRegisterPolicy.Should()
                .Be(policy);

            var name = $"policy-user-{policy}";
            var withoutInvite = await api.Auth.RegisterAsync(
                new AnonymusRegistrationRequest(name),
                token
            );
            withoutInvite
                .StatusCode.Should()
                .Be(
                    policy == AnonymousRegisterPolicy.Allow
                        ? HttpStatusCode.OK
                        : HttpStatusCode.BadRequest
                );

            if (policy == AnonymousRegisterPolicy.AllowOnInvite)
            {
                var invalidInvite = await api.Auth.RegisterAsync(
                    new AnonymusRegistrationRequest(name, "not-a-valid-invitation"),
                    token
                );
                invalidInvite.StatusCode.Should().Be(HttpStatusCode.BadRequest);

                var withInvite = await api.Auth.RegisterAsync(
                    new AnonymusRegistrationRequest(name, invitation.Code),
                    token
                );
                withInvite.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            await using var scope = policyFactory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Accounts.SingleAsync(x => x.Nickname == name, token);
            var isMember = await db.GuildUsers.AnyAsync(
                x => x.GuildId == guild.Id && x.UserId == user.Id,
                token
            );
            isMember.Should().Be(policy == AnonymousRegisterPolicy.AllowOnInvite);
        }

        [Theory]
        [InlineData(AnonymousRegisterPolicy.Allow)]
        [InlineData(AnonymousRegisterPolicy.AllowOnInvite)]
        public async Task CredentialsAreAtomicForAnonymousAccounts(AnonymousRegisterPolicy policy)
        {
            var token = TestContext.Current.CancellationToken;
            var owner = await RegisterAsync($"credentials-owner-{policy}");
            var takenEmail = $"credentials-taken-{policy}@example.test";
            await owner.Auth.AddCredentials(takenEmail, "valid-password");
            var guild = await owner.Guilds.Create($"credentials-guild-{policy}");
            var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
            await using var policyFactory = Factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting((AppOptions x) => x.AnonymousRegisterPolicy, policy);
                builder.ConfigureServices(services =>
                    services.AddScoped<IUserValidator<Identity>, RejectEmailValidator>()
                );
            });
            var name = $"credentials-user-{policy}";
            using var registrationApi = ApiClientSession.Create(policyFactory);
            var register = await registrationApi.Auth.RegisterAsync(
                new AnonymusRegistrationRequest(
                    name,
                    policy == AnonymousRegisterPolicy.AllowOnInvite ? invitation.Code : null
                ),
                token
            );
            register.StatusCode.Should().Be(HttpStatusCode.OK);
            using var userApi = ApiClientSession.Create(policyFactory, register.Ok()!.AccessToken);

            long userId;
            await using (var scope = policyFactory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                userId = await db
                    .Accounts.Where(x => x.Nickname == name)
                    .Select(x => x.Id)
                    .SingleAsync(token);
            }

            async Task<CredentialState> ReadState()
            {
                await using var scope = policyFactory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var identity = await db
                    .Users.AsNoTracking()
                    .SingleAsync(x => x.Id == userId, token);
                return new(
                    identity.UserName,
                    identity.NormalizedUserName,
                    identity.Email,
                    identity.NormalizedEmail,
                    identity.PasswordHash,
                    identity.SecurityStamp,
                    identity.ConcurrencyStamp
                );
            }

            async Task<List<AuditLogEntry>> ReadCredentialAudits()
            {
                await using var scope = policyFactory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var payloads = await db
                    .AuditOutbox.AsNoTracking()
                    .Select(x => x.Payload)
                    .ToListAsync(token);
                return payloads
                    .Select(payload => JsonSerializer.Deserialize<AuditEventEnvelope>(payload))
                    .OfType<AuditEventEnvelope>()
                    .Select(x => x.Entry)
                    .Where(x =>
                        x.Action == "auth.credentials.add" && x.ActorId == userId.ToString()
                    )
                    .ToList();
            }

            var original = await ReadState();
            foreach (
                var (email, password, expectedStatus, errorCode) in new[]
                {
                    (takenEmail, "valid-password", HttpStatusCode.BadRequest, "DuplicateUserName"),
                    (
                        $"credentials-short-{policy}@example.test",
                        "x",
                        HttpStatusCode.BadRequest,
                        "PasswordTooShort"
                    ),
                    (
                        $"email-failure-{policy}@example.test",
                        "valid-password",
                        HttpStatusCode.BadRequest,
                        "RejectedEmail"
                    ),
                    (
                        $"email-throw-{policy}@example.test",
                        "valid-password",
                        HttpStatusCode.InternalServerError,
                        (string?)null
                    ),
                }
            )
            {
                var response = await userApi.Auth.AddCredentialsAsync(
                    new AddCredentialsRequest(email, password),
                    token
                );
                response.StatusCode.Should().Be(expectedStatus);
                if (errorCode is not null)
                {
                    response.BadRequest()!.Errors.Should().ContainKey(errorCode);
                }
                (await ReadState()).Should().Be(original);
            }

            (await ReadCredentialAudits())
                .Select(x => x.Outcome)
                .Should()
                .BeEquivalentTo([
                    AuditLogOutcome.Invalid,
                    AuditLogOutcome.Invalid,
                    AuditLogOutcome.Invalid,
                    AuditLogOutcome.Failed,
                ]);

            var validEmail = $"credentials-valid-{policy}@example.test";
            var success = await userApi.Auth.AddCredentialsAsync(
                new AddCredentialsRequest(validEmail, "valid-password"),
                token
            );
            success.StatusCode.Should().Be(HttpStatusCode.NoContent);
            var saved = await ReadState();
            saved.UserName.Should().Be(validEmail);
            saved.Email.Should().Be(validEmail);
            saved.PasswordHash.Should().NotBeNullOrEmpty();

            var login = await registrationApi.Auth.PostLoginAsync(
                new LoginRequest(validEmail, "valid-password"),
                cancellationToken: token
            );
            login.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        private sealed record CredentialState(
            string? UserName,
            string? NormalizedUserName,
            string? Email,
            string? NormalizedEmail,
            string? PasswordHash,
            string? SecurityStamp,
            string? ConcurrencyStamp
        );

        public sealed class RejectEmailValidator : IUserValidator<Identity>
        {
            public Task<IdentityResult> ValidateAsync(UserManager<Identity> manager, Identity user)
            {
                if (
                    user.Email?.StartsWith("email-throw-", StringComparison.OrdinalIgnoreCase)
                    == true
                )
                    throw new InvalidOperationException("Email validation failed unexpectedly.");

                return Task.FromResult(
                    user.Email?.StartsWith("email-failure-", StringComparison.OrdinalIgnoreCase)
                    == true
                        ? IdentityResult.Failed(
                            new IdentityError
                            {
                                Code = "RejectedEmail",
                                Description = "Email rejected for testing.",
                            }
                        )
                        : IdentityResult.Success
                );
            }
        }
    }

    [Fact]
    public async Task RoleAssignmentsUseCurrentSqlStateWithoutLocalCache()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("cache-owner");
        var member = await RegisterAsync("cache-member");
        var outsider = await RegisterAsync("cache-outsider");
        var guild = await owner.Guilds.Create("cache-guild");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
        await member.Guilds.Join(invitation.Code);
        await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.None, token);
        var role = await owner.Guilds.CreateRole(
            guild.Id,
            "cache-reader",
            GuildPermissions.ReadContent
        );

        (await owner.Guilds.AssignRoleStatus(role.Id, outsider.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Guilds.AssignRoleStatus(role.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);

        (await owner.Guilds.AssignRoleStatus(role.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);

        (await owner.Guilds.UnassignRoleStatus(role.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);

        var channelId = guild.Channels!.First().Id;
        (await member.Channels.GetMessagesStatus(channelId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await outsider.Channels.GetMessagesStatus(channelId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
    }
}

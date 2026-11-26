
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Okidoki.Api.Configuration;
using Okidoki.Api.Extensions;
using Okidoki.App.Infrastructure.Base;
using Okidoki.App.Infrastructure.Guards;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Okidoki.Api.Tests;

public sealed class GuildAdministrationTests(ApiWebApplicationFactory factory,
    ITestOutputHelper output)
    : BaseIntegrationTest(factory, output),
        IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task UpdatingGuildNameRequiresManageProfile()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("profile-owner");
        var member = await RegisterAsync("profile-member");
        var outsider = await RegisterAsync("profile-outsider");
        var guild = await owner.CreateGuild("profile-guild");
        var invitation = await owner.CreateGuildInvitation(guild.Id, 1);
        await member.JoinGuild(invitation.Code);
        var role = await owner.CreateRole(guild.Id, "profile-manager", GuildPermissions.ManageProfile);

        (await member.UpdateGuildNameStatus(guild.Id, "denied", token)).Should().Be(HttpStatusCode.NotFound);
        (await outsider.UpdateGuildNameStatus(guild.Id, "denied", token)).Should().Be(HttpStatusCode.NotFound);
        (await owner.UpdateGuildNameStatus(guild.Id, "owner-name", token)).Should().Be(HttpStatusCode.OK);
        (await owner.AssignRoleStatus(role.Id, member.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.UpdateGuildNameStatus(guild.Id, "  member-name  ", token)).Should().Be(HttpStatusCode.OK);
        (await owner.GetGuild(guild.Id)).Name.Should().Be("member-name");
        (await owner.UnassignRoleStatus(role.Id, member.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.UpdateGuildNameStatus(guild.Id, "denied-again", token)).Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AdministratorsManageRolesAndInvitationsButCannotKickTheOwner()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("admin-owner");
        var member = await RegisterAsync("admin-member");
        var target = await RegisterAsync("admin-target");
        var outsider = await RegisterAsync("admin-outsider");
        var guild = await owner.CreateGuild("admin-guild");
        var otherGuild = await outsider.CreateGuild("admin-other-guild");
        var invitation = await owner.CreateGuildInvitation(guild.Id, 2);
        await member.JoinGuild(invitation.Code);
        await target.JoinGuild(invitation.Code);
        var adminRole = await owner.CreateRole(guild.Id, "admin", GuildPermissions.Administrator);
        var inviteRole = await owner.CreateRole(guild.Id, "invite", GuildPermissions.CreateInvitation);
        var otherRole = await outsider.CreateRole(otherGuild.Id, "other", GuildPermissions.Administrator);

        (await member.CreateInvitationStatus(guild.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await outsider.CreateInvitationStatus(guild.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.CreateRoleStatus(guild.Id, GuildPermissions.Administrator, token)).Should().Be(HttpStatusCode.NotFound);
        (await outsider.CreateRoleStatus(guild.Id, GuildPermissions.Administrator, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.AssignRoleStatus(adminRole.Id, member.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.UnassignRoleStatus(adminRole.Id, owner.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.RemoveRoleStatus(adminRole.Id, token)).Should().Be(HttpStatusCode.NotFound);

        (await owner.AssignRoleStatus(inviteRole.Id, target.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await target.CreateInvitationStatus(guild.Id, token)).Should().Be(HttpStatusCode.OK);
        (await target.CreateRoleStatus(guild.Id, GuildPermissions.None, token)).Should().Be(HttpStatusCode.NotFound);
        (await owner.AssignRoleStatus(adminRole.Id, member.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.CreateInvitationStatus(guild.Id, token)).Should().Be(HttpStatusCode.OK);
        (await member.CreateRoleStatus(guild.Id, GuildPermissions.KickUser, token)).Should().Be(HttpStatusCode.OK);
        (await member.AssignRoleStatus(otherRole.Id, outsider.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.RemoveRoleStatus(otherRole.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.UnassignRoleStatus(inviteRole.Id, target.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.AssignRoleStatus(inviteRole.Id, target.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.KickUserStatus(guild.Id, owner.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.KickUserStatus(guild.Id, target.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.RemoveRoleStatus(inviteRole.Id, token)).Should().Be(HttpStatusCode.NoContent);
        (await owner.UnassignRoleStatus(adminRole.Id, member.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.CreateRoleStatus(guild.Id, GuildPermissions.None, token)).Should().Be(HttpStatusCode.NotFound);
    }
}

public sealed class AuthControllerTests(ApiWebApplicationFactory factory,
    ITestOutputHelper output)
    : BaseIntegrationTest(factory, output),
        IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task InvalidInputReturnsExistingHttpErrorShapes()
    {
        var token = TestContext.Current.CancellationToken;
        using var client = Factory.CreateClient();
        using var register = await client.PostAsJsonAsync("/api/auth/registerUser", new
        {
            profileName = "invalid-email-registration",
            guildInvitationCode = (string?)null,
            email = "not-an-email",
            password = "valid-password",
        }, token);
        register.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var registerBody = JsonDocument.Parse(await register.Content.ReadAsStringAsync(token));
        registerBody.RootElement.GetProperty("errors").GetProperty("InvalidEmail").GetArrayLength().Should().Be(1);

        using var validRegister = await client.PostAsJsonAsync("/api/auth/registerUser", new
        {
            profileName = "valid-email-registration",
            guildInvitationCode = (string?)null,
            email = "valid-email-registration@example.test",
            password = "valid-password",
        }, token);
        validRegister.StatusCode.Should().Be(HttpStatusCode.Created);

        var user = await RegisterAsync("validation-user");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        using var credentials = await client.PostAsJsonAsync("/api/auth/credentials", new
        {
            email = "not-an-email",
            password = "valid-password",
        }, token);
        credentials.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var credentialsBody = JsonDocument.Parse(await credentials.Content.ReadAsStringAsync(token));
        credentialsBody.RootElement.GetProperty("errors").GetProperty("InvalidEmail").GetArrayLength().Should().Be(1);
        using var validCredentials = await client.PostAsJsonAsync("/api/auth/credentials", new
        {
            email = "validation-user@example.test",
            password = "valid-password",
        }, token);
        validCredentials.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var guild = await user.CreateGuild("validation-guild");
        using var role = await client.PostAsJsonAsync($"/api/guilds/{guild.Id}/roles", new
        {
            name = " EVERYONE ",
            permissions = 0,
        }, token);
        role.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await role.Content.ReadAsStringAsync(token)).Should().Be("\"The everyone role name is reserved.\"");

        using var avatarForm = new MultipartFormDataContent();
        avatarForm.Add(new ByteArrayContent([]), "avatar", "avatar.png");
        using var avatar = await client.PatchAsync("/api/userprofile/SetAvatar", avatarForm, token);
        avatar.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await avatar.Content.ReadAsStringAsync(token)).Should().Be("\"A non-empty image file is required.\"");
    }

    [RequiresPermission(GuildPermissions.KickUser | GuildPermissions.BanUser)]
    private sealed record MultiPermissionOperation(long ChannelId) : IGuildChannelOperation;

    [Fact]
    public async Task MessageCommandsRequirePermissionMembershipAndTheCorrectAuthorAndChannel()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("message-owner");
        var member = await RegisterAsync("message-member");
        var outsider = await RegisterAsync("message-outsider");
        var guild = await owner.CreateGuild("message-guild");
        var otherGuild = await member.CreateGuild("message-other-guild");
        var channel = guild.Channels!.First().Id;
        var otherChannel = otherGuild.Channels!.First().Id;
        var invitation = await owner.CreateGuildInvitation(guild.Id, 1);
        await member.JoinGuild(invitation.Code);

        var (status, message) = await member.SendMessage(channel, "hello", token);
        status.Should().Be(HttpStatusCode.OK);
        message.Should().NotBeNull();
        (await outsider.SendMessage(channel, "denied", token)).Status.Should().Be(HttpStatusCode.NotFound);
        (await owner.EditMessage(channel, message!.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await owner.DeleteMessage(channel, message.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.EditMessage(otherChannel, message.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.DeleteMessage(otherChannel, message.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.EditMessage(channel, message.Id, token)).Should().Be(HttpStatusCode.OK);

        await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.None, token);
        (await member.SendMessage(channel, "denied", token)).Status.Should().Be(HttpStatusCode.NotFound);
        (await member.EditMessage(channel, message.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await member.DeleteMessage(channel, message.Id, token)).Should().Be(HttpStatusCode.NotFound);

        var sendRole = await owner.CreateRole(guild.Id, "sender", GuildPermissions.SendMessages);
        (await owner.AssignRoleStatus(sendRole.Id, member.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.DeleteMessage(channel, message.Id, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.DeleteMessage(channel, message.Id, token)).Should().Be(HttpStatusCode.NoContent);
        (await member.EditMessage(channel, message.Id, token)).Should().Be(HttpStatusCode.InternalServerError);
    }

    public sealed class AnonymousRegistrationPolicyTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
        : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
    {
        [Theory]
        [InlineData(AnonymousRegister.Allow)]
        [InlineData(AnonymousRegister.AllowOnInvite)]
        public async Task RegistrationRespectsConfiguredPolicy(AnonymousRegister policy)
        {
            var token = TestContext.Current.CancellationToken;
            var owner = await RegisterAsync($"policy-owner-{policy}");
            var guild = await owner.CreateGuild($"policy-guild-{policy}");
            var invitation = await owner.CreateGuildInvitation(guild.Id, 1);
            await using var policyFactory = Factory.WithWebHostBuilder(builder =>
                builder.UseSetting((AppOptions x) => x.AnonymousRegisterPolicy, policy));
            using var client = policyFactory.CreateClient();
            policyFactory.Services.GetRequiredService<IOptions<AppOptions>>().Value.AnonymousRegisterPolicy
                .Should().Be(policy);

            var name = $"policy-user-{policy}";
            using var withoutInvite = await client.PostAsJsonAsync("/api/auth/registerAnonymus",
                new { profileName = name, guildInvitationCode = (string?)null }, token);
            withoutInvite.StatusCode.Should().Be(
                policy == AnonymousRegister.Allow ? HttpStatusCode.OK : HttpStatusCode.BadRequest);

            if (policy == AnonymousRegister.AllowOnInvite)
            {
                using var invalidInvite = await client.PostAsJsonAsync("/api/auth/registerAnonymus",
                    new { profileName = name, guildInvitationCode = "not-a-valid-invitation" }, token);
                invalidInvite.StatusCode.Should().Be(HttpStatusCode.BadRequest);

                using var withInvite = await client.PostAsJsonAsync("/api/auth/registerAnonymus",
                    new { profileName = name, guildInvitationCode = invitation.Code }, token);
                withInvite.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            await using var scope = policyFactory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Accounts.SingleAsync(x => x.Nickname == name, token);
            var isMember = await db.GuildUsers.AnyAsync(
                x => x.GuildId == guild.Id && x.UserId == user.Id, token);
            isMember.Should().Be(policy == AnonymousRegister.AllowOnInvite);
        }

        [Theory]
        [InlineData(AnonymousRegister.Allow)]
        [InlineData(AnonymousRegister.AllowOnInvite)]
        public async Task CredentialsAreAtomicForAnonymousAccounts(AnonymousRegister policy)
        {
            var token = TestContext.Current.CancellationToken;
            var owner = await RegisterAsync($"credentials-owner-{policy}");
            var takenEmail = $"credentials-taken-{policy}@example.test";
            await owner.AddCredentials(takenEmail, "valid-password");
            var guild = await owner.CreateGuild($"credentials-guild-{policy}");
            var invitation = await owner.CreateGuildInvitation(guild.Id, 1);
            await using var policyFactory = Factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting((AppOptions x) => x.AnonymousRegisterPolicy, policy);
                builder.ConfigureServices(services =>
                    services.AddScoped<IUserValidator<Identity>, RejectEmailValidator>());
            });
            using var client = policyFactory.CreateClient();
            var name = $"credentials-user-{policy}";
            using var register = await client.PostAsJsonAsync("/api/auth/registerAnonymus", new
            {
                profileName = name,
                guildInvitationCode = policy == AnonymousRegister.AllowOnInvite ? invitation.Code : null,
            }, token);
            register.StatusCode.Should().Be(HttpStatusCode.OK);
            using var payload = JsonDocument.Parse(await register.Content.ReadAsStringAsync(token));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", payload.RootElement.GetProperty("accessToken").GetString());

            long userId;
            await using (var scope = policyFactory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                userId = await db.Accounts.Where(x => x.Nickname == name).Select(x => x.Id).SingleAsync(token);
            }

            async Task<CredentialState> ReadState()
            {
                await using var scope = policyFactory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var identity = await db.Users.AsNoTracking().SingleAsync(x => x.Id == userId, token);
                return new(identity.UserName, identity.NormalizedUserName, identity.Email,
                    identity.NormalizedEmail, identity.PasswordHash, identity.SecurityStamp, identity.ConcurrencyStamp);
            }

            var original = await ReadState();
            foreach (var (email, password, expectedStatus, errorCode) in new[]
            {
                (takenEmail, "valid-password", HttpStatusCode.BadRequest, "DuplicateUserName"),
                ($"credentials-short-{policy}@example.test", "x", HttpStatusCode.BadRequest, "PasswordTooShort"),
                ($"email-failure-{policy}@example.test", "valid-password", HttpStatusCode.BadRequest, "RejectedEmail"),
                ($"email-throw-{policy}@example.test", "valid-password", HttpStatusCode.InternalServerError, (string?)null),
            })
            {
                using var response = await client.PostAsJsonAsync("/api/auth/credentials", new { email, password }, token);
                response.StatusCode.Should().Be(expectedStatus);
                if (errorCode is not null)
                {
                    using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                    error.RootElement.GetProperty("errors").TryGetProperty(errorCode, out _).Should().BeTrue();
                }
                (await ReadState()).Should().Be(original);
            }

            var validEmail = $"credentials-valid-{policy}@example.test";
            using var success = await client.PostAsJsonAsync("/api/auth/credentials",
                new { email = validEmail, password = "valid-password" }, token);
            success.StatusCode.Should().Be(HttpStatusCode.NoContent);
            var saved = await ReadState();
            saved.UserName.Should().Be(validEmail);
            saved.Email.Should().Be(validEmail);
            saved.PasswordHash.Should().NotBeNullOrEmpty();

            using var login = await client.PostAsJsonAsync("/api/auth/login",
                new { email = validEmail, password = "valid-password" }, token);
            login.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        private sealed record CredentialState(
            string? UserName, string? NormalizedUserName, string? Email, string? NormalizedEmail,
            string? PasswordHash, string? SecurityStamp, string? ConcurrencyStamp);

        public sealed class RejectEmailValidator : IUserValidator<Identity>
        {
            public Task<IdentityResult> ValidateAsync(UserManager<Identity> manager, Identity user)
            {
                if (user.Email?.StartsWith("email-throw-", StringComparison.OrdinalIgnoreCase) == true)
                    throw new InvalidOperationException("Email validation failed unexpectedly.");

                return Task.FromResult(user.Email?.StartsWith("email-failure-", StringComparison.OrdinalIgnoreCase) == true
                    ? IdentityResult.Failed(new IdentityError { Code = "RejectedEmail", Description = "Email rejected for testing." })
                    : IdentityResult.Success);
            }
        }
    }

    [Fact]
    public async Task OnlineCacheTest()
    {
        var dump = cache.Dump();
        dump.Guilds.Should().BeEmpty();
        dump.Users.Should().BeEmpty();

        var tUsers = await Task.WhenAll(
            Enumerable.Range(1, 10)
                .Select((x) => RegisterAsync($"usr_{x}")));

        var userIds = tUsers.Select(x => x.UserId);
        Output.WriteLine($"userIds: {string.Join(", ", userIds)}");

        dump = cache.Dump();
        userIds.Should().HaveCount(10).And.BeEquivalentTo(dump.Users.Keys);

        var g1 = await tUsers[0].CreateGuild("g_1");
        g1.Name.Should().Be("g_1");

        dump = cache.Dump();
        dump.Guilds.Should().ContainKey(g1.Id);
        dump.GetGuildUsers(g1.Id).Should().Contain(tUsers[0].UserId);

        var g1i = await tUsers[0].CreateGuildInvitation(g1.Id, 3);
        g1i.Code.Should().HaveLength(10);

        await tUsers[1].JoinGuild(g1i.Code);

        dump = cache.Dump();
        dump.GetGuildUsers(g1.Id).Should().Contain([tUsers[0].UserId, tUsers[1].UserId]);

        await tUsers[2].JoinGuild(g1i.Code);
        await tUsers[3].JoinGuild(g1i.Code);

        dump = cache.Dump();
        dump.GetGuildUsers(g1.Id).Should().Contain([tUsers[0].UserId, tUsers[1].UserId, tUsers[2].UserId, tUsers[3].UserId]);

        Output.WriteLine($"g1 roles: {string.Join(", ", dump.Guilds[g1.Id].Roles)}");

        var g1_1 = await tUsers[0].GetGuild(g1.Id);

        Output.WriteLine($"g1 roles: {string.Join(", ", g1_1.Roles.Select(x => $"{x.Name} - {x.Id}"))}");

        const GuildPermissions g1_role1_perm = GuildPermissions.ReadContent | GuildPermissions.SendMessages | GuildPermissions.SendAttachments | GuildPermissions.KickUser;

        var g1_role1 = await tUsers[0].CreateRole(g1.Id, "role1", g1_role1_perm);

        g1_1 = await tUsers[0].GetGuild(g1.Id);

        Output.WriteLine($"g1 roles: {string.Join(", ", g1_1.Roles.Select(x => $"{x.Name} - {x.Id}"))}");

        dump = cache.Dump();
        var g1_r1d = dump.Guilds[g1_1.Id].Roles[g1_role1.Id];
        g1_r1d.Permissions.Should().Be(g1_role1_perm);

        Output.WriteLine($"g1_r1d.Perm: {g1_r1d.Permissions}");

        await using var scope = Factory.Services.CreateAsyncScope();
        var guildRepository = scope.ServiceProvider.GetRequiredService<IGuildRepository>();
        var memberId = tUsers[1].UserId;
        var nonMemberId = tUsers[4].UserId;
        var cancellationToken = TestContext.Current.CancellationToken;

        (await tUsers[0].AssignRoleStatus(g1_role1.Id, nonMemberId, cancellationToken)).Should().Be(HttpStatusCode.NotFound);
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEmpty();

        (await tUsers[0].AssignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEquivalentTo([memberId]);
        (await guildRepository.GetCacheAsync(g1.Id, cancellationToken)).Roles[g1_role1.Id].Users.Should().BeEquivalentTo([memberId]);

        cache.RemoveRole(g1.Id, g1_role1.Id);
        (await tUsers[0].AssignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEquivalentTo([memberId]);

        (await tUsers[0].UnassignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEmpty();
        (await guildRepository.GetCacheAsync(g1.Id, cancellationToken)).Roles[g1_role1.Id].Users.Should().BeEmpty();
        (await tUsers[0].UnassignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NotFound);

        (await tUsers[0].AssignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        cache.RemoveRole(g1.Id, g1_role1.Id);
        (await tUsers[0].UnassignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEmpty();

        var channelId = g1.Channels!.First().Id;
        var authorization = scope.ServiceProvider.GetRequiredService<IGuildAuthorizationService>();
        var userContext = new UserContext { UserId = memberId };
        var guard = new GuildChannelGuard<MultiPermissionOperation>(userContext, cache, authorization);
        var operation = new MultiPermissionOperation(channelId);

        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();
        (await tUsers[0].AssignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();

        var banRole = await tUsers[0].CreateRole(g1.Id, "ban", GuildPermissions.BanUser);
        (await tUsers[0].AssignRoleStatus(banRole.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeFalse();
        (await tUsers[0].UnassignRoleStatus(banRole.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();

        userContext.UserId = tUsers[0].UserId;
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeFalse();
        userContext.UserId = nonMemberId;
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();
        (await guard.DecideAsync(new MultiPermissionOperation(-1), cancellationToken)).IsDenied.Should().BeTrue();

        (await tUsers[1].GetMessagesStatus(channelId, cancellationToken)).Should().Be(HttpStatusCode.OK);
        (await tUsers[4].GetMessagesStatus(channelId, cancellationToken)).Should().Be(HttpStatusCode.NotFound);
        (await tUsers[0].UnassignRoleStatus(g1_role1.Id, memberId, cancellationToken)).Should().Be(HttpStatusCode.NoContent);
        await SetEveryonePermissionsAsync(g1.Id, GuildPermissions.None, cancellationToken);
        (await tUsers[1].GetMessagesStatus(channelId, cancellationToken)).Should().Be(HttpStatusCode.NotFound);
        
        // dump.get(g1.Id).Should().Contain([tUsers[0].UserId, tUsers[1].UserId, tUsers[2].UserId, tUsers[3].UserId]);

    }
}

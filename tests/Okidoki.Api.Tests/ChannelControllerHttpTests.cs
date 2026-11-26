using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Okidoki.Api.Controllers;
using Okidoki.Api.Extensions;
using Okidoki.App.Contracts;
using Okidoki.App.Infrastructure.Commands.Channel;

namespace Okidoki.Api.Tests;

public sealed class ChannelControllerHttpTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MessageCommandsUseRouteChannelId(bool includeConflictingBodyChannelId)
    {
        var mediator = DispatchProxy.Create<ICommandMediator, CommandMediatorProxy>();
        var proxy = (CommandMediatorProxy)mediator;
        using var host = await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddSingleton(mediator);
                    services.AddSingleton(DispatchProxy.Create<IQueryMediator, CommandMediatorProxy>());
                    services.AddControllers().AddApplicationPart(typeof(ChannelController).Assembly);
                    services.Configure<RouteOptions>(options =>
                        options.ConstraintMap.Add("SnowflakeId", typeof(SnowflakeIdRouteConstraint)));
                    services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("test", _ => { });
                    services.AddAuthorization();
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                }))
            .StartAsync(TestContext.Current.CancellationToken);
        using var client = host.GetTestClient();
        var token = TestContext.Current.CancellationToken;
        object postBody = includeConflictingBodyChannelId ? new { content = "new", channelId = 99L } : new { content = "new" };
        object patchBody = includeConflictingBodyChannelId ? new { messageId = 42, content = "edited", channelId = 99L } : new { messageId = 42, content = "edited" };
        object deleteBody = includeConflictingBodyChannelId ? new { messageId = 42, channelId = 99L } : new { messageId = 42 };

        using var post = await client.PostAsJsonAsync("/api/channel/10", postBody, token);
        post.StatusCode.Should().Be(HttpStatusCode.OK);
        proxy.Commands.Last().Should().Be(new PostMessageCommand(10, "new"));

        using var patch = await client.PatchAsJsonAsync("/api/channel/10", patchBody, token);
        patch.StatusCode.Should().Be(HttpStatusCode.OK);
        proxy.Commands.Last().Should().Be(new EditMessageCommand(10, 42, "edited"));

        using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, "/api/channel/10")
        {
            Content = JsonContent.Create(deleteBody),
        };
        using var delete = await client.SendAsync(deleteRequest, token);
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        proxy.Commands.Last().Should().Be(new DeleteMessageCommand(10, 42));
        proxy.Commands.Should().HaveCount(3);

        using var invalid = await client.PostAsJsonAsync("/api/channel/10", new { }, token);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        proxy.Commands.Should().HaveCount(3);
    }

    public sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "2")], "test");
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), "test")));
        }
    }

    public class CommandMediatorProxy : DispatchProxy
    {
        public List<object> Commands { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(ICommandMediator.SendAsync) || args is null)
                throw new NotSupportedException(targetMethod?.Name);

            var command = args[0]!;
            Commands.Add(command);
            if (command is DeleteMessageCommand)
                return Task.CompletedTask;

            return Task.FromResult(new ChatMessageDto
            {
                Id = 42,
                GuildChannelId = 10,
                SenderId = 2,
                Content = command is PostMessageCommand post ? post.Content : ((EditMessageCommand)command).Content,
                SendTime = DateTime.UtcNow,
            });
        }
    }
}

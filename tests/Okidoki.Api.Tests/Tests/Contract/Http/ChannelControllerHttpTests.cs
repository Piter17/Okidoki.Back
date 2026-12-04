using System.Net;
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
using ClientDeleteMessageRequest = Okidoki.Client.Model.DeleteMessageRequest;
using ClientEditMessageRequest = Okidoki.Client.Model.EditMessageRequest;
using ClientSendMessageRequest = Okidoki.Client.Model.SendMessageRequest;

namespace Okidoki.Api.Tests.Tests.Contract.Http;

public sealed class ChannelControllerHttpTests
{
    [Fact]
    public async Task GeneratedClientUsesRouteChannelId()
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
                    services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
                        options.JsonSerializerOptions.Converters.Add(
                            new SnowflakeIdJsonConverter(
                                Okidoki.Api.Configuration.SnowflakeMode.Long
                            )
                        )
                    );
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
        var token = TestContext.Current.CancellationToken;
        var server = host.GetTestServer();
        using var api = ApiClientSession.Create(
            server.BaseAddress,
            server.CreateHandler
        );

        var post = await api.Channels.SendMessageAsync(
            10,
            new ClientSendMessageRequest("new"),
            token
        );
        post.StatusCode.Should().Be(HttpStatusCode.OK);
        proxy.Commands.Last().Should().Be(new PostMessageCommand(10, "new"));

        var patch = await api.Channels.EditMessageAsync(
            10,
            new ClientEditMessageRequest(42, "edited"),
            token
        );
        patch.StatusCode.Should().Be(HttpStatusCode.OK, patch.RawContent);
        proxy.Commands.Last().Should().Be(new EditMessageCommand(10, 42, "edited"));

        var delete = await api.Channels.DeleteMessageAsync(
            10,
            new ClientDeleteMessageRequest(42),
            token
        );
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        proxy.Commands.Last().Should().Be(new DeleteMessageCommand(10, 42));
        proxy.Commands.Should().HaveCount(3);

        var invalid = await api.Channels.SendMessageAsync(
            10,
            new ClientSendMessageRequest(null!),
            token
        );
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

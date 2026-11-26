using System.Net;
using System.Reflection;
using System.Text.Json;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Okidoki.Api.Configuration;
using Okidoki.Api.Extensions;
using Okidoki.App.Contracts;
using Okidoki.App.Infrastructure.Queries.Channel;

namespace Okidoki.Api.Tests;

public sealed class SnowflakeOpenApiTests
{
    [Theory]
    [InlineData(SnowflakeMode.String, "string", null)]
    [InlineData(SnowflakeMode.Long, "integer", "int64")]
    public async Task ChannelParametersReferenceSnowflakeSchema(SnowflakeMode mode, string type, string? format)
    {
        await using var factory = CreateFactory(mode);
        using var client = factory.CreateClient();
        using var json = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken));

        var root = json.RootElement;
        var operation = root.GetProperty("paths").GetProperty("/api/Channel/{channelId}").GetProperty("get");
        var parameters = operation.GetProperty("parameters").EnumerateArray().ToArray();
        foreach (var name in new[] { "channelId", "cursor" })
        {
            var parameter = parameters.Single(p => p.GetProperty("name").GetString() == name);
            parameter.GetProperty("schema").GetProperty("$ref").GetString()
                .Should().Be("#/components/schemas/SnowflakeId");
            if (name == "channelId")
                parameter.GetProperty("required").GetBoolean().Should().BeTrue();
        }

        operation.TryGetProperty("requestBody", out _).Should().BeFalse();
        var schema = root.GetProperty("components").GetProperty("schemas").GetProperty("SnowflakeId");
        schema.GetProperty("type").GetString().Should().Be(type);
        if (format is not null)
            schema.GetProperty("format").GetString().Should().Be(format);
        else
            schema.TryGetProperty("format", out _).Should().BeFalse();
    }

    [Fact]
    public async Task ChannelIdAndCursorAreBoundFromUrl()
    {
        var mediator = DispatchProxy.Create<IQueryMediator, QueryMediatorProxy>();
        var proxy = (QueryMediatorProxy)mediator;
        await using var factory = CreateFactory(SnowflakeMode.String, mediator);
        using var client = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;

        using var response = await client.GetAsync("/api/channel/123?cursor=456", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        proxy.Query.Should().NotBeNull();
        proxy.Query!.ChannelId.Should().Be(123);
        proxy.Query.Cursor.Should().Be(456);

        using var invalid = await client.GetAsync("/api/channel/123?cursor=invalid", token);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var noCursor = await client.GetAsync("/api/channel/123", token);
        noCursor.StatusCode.Should().Be(HttpStatusCode.OK);
        proxy.Query!.Cursor.Should().BeNull();

        using var invalidChannel = await client.GetAsync("/api/channel/invalid", token);
        invalidChannel.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static WebApplicationFactory<Program> CreateFactory(SnowflakeMode mode, IQueryMediator? mediator = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:AppDb", "Server=localhost;Database=Test;User Id=unused;Password=unused;TrustServerCertificate=True");
            builder.UseSetting("ConnectionStrings:BlobStorage", "UseDevelopmentStorage=true");
            builder.UseSetting((ImageStorageOptions x) => x.Provider, ImageStorageProvider.Azure);
            builder.UseSetting((AppOptions x) => x.SnowflakeMode, mode);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                if (mediator is not null)
                {
                    services.RemoveAll<IQueryMediator>();
                    services.AddSingleton(mediator);
                    services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = "test";
                        options.DefaultChallengeScheme = "test";
                    }).AddScheme<AuthenticationSchemeOptions, ChannelControllerHttpTests.TestAuthenticationHandler>("test", _ => { });
                    services.PostConfigure<AuthorizationOptions>(options =>
                    {
                        options.DefaultPolicy = new AuthorizationPolicyBuilder("test").RequireAuthenticatedUser().Build();
                        options.FallbackPolicy = options.DefaultPolicy;
                    });
                }
            });
        });
    }

    public class QueryMediatorProxy : DispatchProxy
    {
        public GetMessagesQuery? Query { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IQueryMediator.QueryAsync) || args?[0] is not GetMessagesQuery query)
                throw new NotSupportedException(targetMethod?.Name);

            Query = query;
            return Task.FromResult<IReadOnlyList<ChatMessageDto>>([]);
        }
    }
}

using Microsoft.AspNetCore.Diagnostics;
using System.Reflection;
using Okidoki.Api.Controllers;
using Okidoki.Api.Extensions;
using Okidoki.Api.Hubs;
using Okidoki.Api.Initialization;
using Okidoki.Api.OpenApi;
using Okidoki.App.Exceptions;
using Okidoki.Domain.Entities;
using Scalar.AspNetCore;
using Okidoki.Api.Middlewares;
using Okidoki.Api.Json;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using Okidoki.Api.Services;
using Okidoki.App.Infrastructure.Commands.Friend;

if (args.Length > 0 && args[0] == "rebuild-guild-authorization")
{
    var configuration = WebApplication.CreateBuilder(args).Configuration;
    Environment.ExitCode = await GuildAuthorizationRebuildCommand.RunAsync(args[1..], configuration);
    return;
}
if (args.Length > 0 && args[0] == "system-role")
{
    var configuration = WebApplication.CreateBuilder(args).Configuration;
    Environment.ExitCode = await SystemRoleCommand.RunAsync(args[1..], configuration);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var isOpenApiGeneration = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

if (isOpenApiGeneration)
{
    builder.Configuration["ConnectionStrings:AppDb"] ??= "Server=localhost;Database=OpenApiBuild;User Id=unused;Password=unused;TrustServerCertificate=True";
    builder.Configuration["ConnectionStrings:BlobStorage"] ??= "UseDevelopmentStorage=true";
    builder.Configuration["ConnectionStrings:Redis"] ??= "localhost:6379,abortConnect=false";
    builder.Configuration["AppConfig:DisableRealtimeWorkers"] = "true";
    builder.Configuration.SetValue((ImageStorageOptions x) => x.Provider, ImageStorageProvider.Azure);
    builder.Configuration.SetValue((AppOptions x) => x.JsonLongAsString, false);
    builder.Configuration.SetValue((AppOptions x) => x.SnowflakeMode, SnowflakeMode.Long);
}
else
{
    if (builder.Configuration.GetValue((ImageStorageOptions x) => x.Provider) == ImageStorageProvider.Azure)
        builder.Services.AddHostedService<BlobStorageInitializer>();
}

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddApplicationServices(builder.Configuration);
builder.Services.Configure<RouteOptions>(options =>
{
    options.ConstraintMap.Add("SnowflakeId", typeof(SnowflakeIdRouteConstraint));
});
builder.Services.ConfigureOptions<JsonOptionsSetup>();
builder.Services.AddOpenApi(options =>
{
    options.AddSchemaTransformer<JsonOptionsSetup>();
    options.AddDocumentTransformer<IdentityApiDocumentTransformer>();
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddOperationTransformer<NormalizeOperationNamesTransformer>();
    options.AddOperationTransformer<SnowflakeIdParameterTransformer>();
    options.AddSchemaTransformer<CdnResourceSchemaTransformer>();
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsPolicy", policy =>
    {
        policy
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithOrigins("https://okidoki.fun", "https://test.okidoki.fun", "http://localhost:6226", "https://localhost:6226")
            .AllowCredentials();
    });
});

var app = builder.Build();

if (!isOpenApiGeneration)
{
    app.Use(async (context, next) =>
    {
        context.Response.Headers.Append("Access-Control-Allow-Credentials", "true");
        await next();
    });

    app.UseCors("CorsPolicy");

    app.UseExceptionHandler(new ExceptionHandlerOptions
    {
        AllowStatusCode404Response = true,
        ExceptionHandler = async context =>
        {
            var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            if (exception is FriendRequestValidationException friendRequest)
            {
                context.Response.StatusCode = friendRequest.Outcome switch
                {
                    SendFriendRequestOutcome.TargetNotFound => StatusCodes.Status404NotFound,
                    SendFriendRequestOutcome.Self => StatusCodes.Status400BadRequest,
                    SendFriendRequestOutcome.AlreadyFriends => StatusCodes.Status409Conflict,
                    _ => throw new InvalidOperationException($"Unknown friend request validation outcome: {friendRequest.Outcome}."),
                };
                return;
            }
            if (exception is LiteBusMessageInvalidException invalid)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                if (invalid.MessageType == typeof(RegisterUserCommand) || invalid.MessageType == typeof(AddCredentialsCommand))
                {
                    await Results.ValidationProblem(invalid.Failures
                        .GroupBy(failure => failure.Code ?? failure.Member ?? string.Empty)
                        .ToDictionary(group => group.Key, group => group.Select(failure => failure.Message).ToArray()))
                        .ExecuteAsync(context);
                }
                else
                {
                    await context.Response.WriteAsJsonAsync(string.Join(" ", invalid.Failures.Select(failure => failure.Message)));
                }
                return;
            }
            app.Logger.LogError(exception, "Unhandled exception while processing {Method} {Path}", context.Request.Method, context.Request.Path);
            if (exception is GuildPermissionDeniedException or UnauthorizedAccessException or LiteBusMessageDeniedException)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "An unexpected error occurred.",
            });
        },
    });

    app.UseSimulatedLatency(builder.Configuration);
    app.UseAuthentication();
    app.UseMiddleware<UserContextMiddleware>();
    app.UseAuthorization();
    app.MapHub<RealTimeHub>("/hubs/realtime");

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi("/openapi/{documentName}.yaml").AllowAnonymous();
        app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
        app.MapScalarApiReference(options => options.AddPreferredSecuritySchemes("Bearer")).AllowAnonymous();
    }
}

app.MapGroup(AuthController.ControllerRoute)
    .MapIdentityApi<Identity>()
    .AllowAnonymous();

app.MapGroup(AuthController.ControllerRoute)
    .MapPost("/register", () => Results.NotFound())
    .AllowAnonymous()
    .WithOrder(-1);

app.MapControllers();

var summary = app.Services.GetRequiredService<LiteBusCompositionSummary>();
app.Logger.LogInformation("{Summary}", summary.ToString());

app.Run();

using Microsoft.AspNetCore.Diagnostics;
using System.Reflection;
using Okidoki.Api.Controllers;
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

var builder = WebApplication.CreateBuilder(args);
var isOpenApiGeneration = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

if (isOpenApiGeneration)
{
    builder.Configuration["ConnectionStrings:AppDb"] ??= "Server=localhost;Database=OpenApiBuild;User Id=unused;Password=unused;TrustServerCertificate=True";
    builder.Configuration["ConnectionStrings:BlobStorage"] ??= "UseDevelopmentStorage=true";
    builder.Configuration.SetValue((AppOptions x) => x.JsonLongAsString, false);
}
else
{
    builder.Services.AddHostedService<BlobStorageInitializer>();
    builder.Services.AddHostedService<CacheInitalizer>();
}

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddApplicationServices(builder.Configuration);
builder.Services.ConfigureOptions<JsonOptionsSetup>();
builder.Services.AddOpenApi(options =>
{
    options.AddSchemaTransformer<JsonOptionsSetup>();
    options.AddDocumentTransformer<IdentityApiDocumentTransformer>();
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddOperationTransformer<NormalizeOperationNamesTransformer>();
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

    app.UseExceptionHandler(exceptionApp => exceptionApp.Run(async context =>
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        app.Logger.LogError(exception, "Unhandled exception while processing {Method} {Path}", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = exception is GuildPermissionDeniedException or UnauthorizedAccessException or LiteBusMessageDeniedException
            ? StatusCodes.Status403Forbidden
            : StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new
        {
            error = context.Response.StatusCode == StatusCodes.Status403Forbidden
                ? "You do not have permission to perform this operation."
                : "An unexpected error occurred.",
        });
    }));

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

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Okidoki.App.Attributes;

namespace Okidoki.Api.Json;

public sealed class JsonOptionsSetup(
    IImageStorageSecureService imageStorageService,
    IOptions<AppOptions> config)
    : IConfigureOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>,
      IConfigureOptions<Microsoft.AspNetCore.Mvc.JsonOptions>,
      IConfigureOptions<JsonHubProtocolOptions>,
      IOpenApiSchemaTransformer
{
    private readonly Dictionary<Type, OpenApiSchema> transformDictionary = GetTransformDictionary(config.Value);

    private static Dictionary<Type, OpenApiSchema> GetTransformDictionary(AppOptions config)
    {
        var dictionary = new Dictionary<Type, OpenApiSchema>();
        if (config.JsonLongAsString)
        {
            dictionary[typeof(long)] = new() {Type = JsonSchemaType.String, Format = null};
            dictionary[typeof(long?)] = new() {Type = JsonSchemaType.String | JsonSchemaType.Null, Format = null};
        }
        return dictionary;
    }

    public void Configure(Microsoft.AspNetCore.Http.Json.JsonOptions options)
    {
        Configure(options.SerializerOptions, imageStorageService);
    }

    public void Configure(Microsoft.AspNetCore.Mvc.JsonOptions options)
    {
        Configure(options.JsonSerializerOptions, imageStorageService);
    }

    public void Configure(JsonHubProtocolOptions options)
    {
        Configure(options.PayloadSerializerOptions, imageStorageService);
    }

    private void Configure(JsonSerializerOptions options, IImageStorageSecureService imageStorageService)
    {
        if (config.Value.JsonLongAsString)
        {
            options.Converters.Add(new LongToStringConverter());
        }
        options.Converters.Add(new JsonStringEnumConverter());
        options.NumberHandling = JsonNumberHandling.Strict;
        options.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.TypeInfoResolver = new DefaultJsonTypeInfoResolver()
            .WithAddedModifier(
                JsonExtensions.WithPropertyConverterFor<CdnResourceAttribute>(
                    new CdnResourceAddSasConverter(imageStorageService)
                )
            );
    }

    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (transformDictionary.TryGetValue(context.JsonTypeInfo.Type, out var newSchema))
        {
            schema.Type = newSchema.Type;
            schema.Format = newSchema.Format;
        }

        return Task.CompletedTask;
    }
}


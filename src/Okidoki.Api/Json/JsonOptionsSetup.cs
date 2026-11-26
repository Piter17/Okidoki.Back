using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Okidoki.App.Attributes;
using Okidoki.Domain.Authorization;

namespace Okidoki.Api.Json;

public sealed class JsonOptionsSetup(
    IImageStorageSecureService imageStorageService,
    IOptions<ImageStorageOptions> imageStorageOptions,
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
        options.Converters.Add(new SnowflakeIdJsonConverter(config.Value.SnowflakeMode));
        options.Converters.Add(new FlagsToLongConverter());
        options.Converters.Add(new JsonStringEnumConverter());
        options.NumberHandling = JsonNumberHandling.Strict;
        options.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.TypeInfoResolver = new DefaultJsonTypeInfoResolver()
            .WithAddedModifier(
                JsonExtensions.WithPropertyConverterFor<CdnResourceAttribute>(
                    new CdnResourceAddSasConverter(
                        imageStorageService, config.Value.GetImageReadLifetime(imageStorageOptions.Value.Provider))
                )
            );
    }

    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
        if (type == typeof(SnowflakeId))
        {
            var schemaType = config.Value.SnowflakeMode == SnowflakeMode.String
                ? JsonSchemaType.String
                : JsonSchemaType.Integer;
            var propertyType = context.JsonPropertyInfo?.PropertyType;
            var isNullable = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) is not null
                || (propertyType is not null && Nullable.GetUnderlyingType(propertyType) is not null);
            schema.Type = isNullable ? schemaType | JsonSchemaType.Null : schemaType;
            schema.Format = config.Value.SnowflakeMode == SnowflakeMode.Long ? "int64" : null;
        }

        if (type.IsEnum && Attribute.IsDefined(type, typeof(FlagsAttribute)))
        {
            var propertyType = context.JsonPropertyInfo?.PropertyType;
            var isNullable = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) is not null
                || (propertyType is not null && Nullable.GetUnderlyingType(propertyType) is not null);
            schema.Type = isNullable
                ? JsonSchemaType.Integer | JsonSchemaType.Null
                : JsonSchemaType.Integer;
            var underlyingType = Enum.GetUnderlyingType(type);
            schema.Format = underlyingType == typeof(long) || underlyingType == typeof(ulong)
                ? "int64"
                : "int32";
        }

        if (transformDictionary.TryGetValue(context.JsonTypeInfo.Type, out var newSchema))
        {
            schema.Type = newSchema.Type;
            schema.Format = newSchema.Format;
        }

        return Task.CompletedTask;
    }
}


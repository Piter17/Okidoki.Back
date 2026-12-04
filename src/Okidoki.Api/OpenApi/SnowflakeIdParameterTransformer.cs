using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.OpenApi;

namespace Okidoki.Api.OpenApi;

public sealed class SnowflakeIdParameterTransformer : IOpenApiOperationTransformer
{
    public async Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var description in context.Description.ActionDescriptor.Parameters)
        {
            var parameterType = description.ParameterType;
            if ((Nullable.GetUnderlyingType(parameterType ?? typeof(object)) ?? parameterType) != typeof(SnowflakeId))
                continue;

            var name = description.BindingInfo?.BinderModelName ?? description.Name;
            var source = description.BindingInfo?.BindingSource;
            var parameter = operation.Parameters?.OfType<OpenApiParameter>()
                .FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
                    && (source is null
                        || (source == BindingSource.Path && p.In == ParameterLocation.Path)
                        || (source == BindingSource.Query && p.In == ParameterLocation.Query)));
            if (parameter is null || parameter.In is not (ParameterLocation.Path or ParameterLocation.Query))
                continue;

            var document = context.Document
                ?? throw new InvalidOperationException("The OpenAPI document is not available.");
            document.Components ??= new OpenApiComponents();
            document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
            if (!document.Components.Schemas.ContainsKey(nameof(SnowflakeId)))
            {
                document.Components.Schemas[nameof(SnowflakeId)] =
                    await context.GetOrCreateSchemaAsync(typeof(SnowflakeId), cancellationToken: cancellationToken);
            }

            parameter.Schema = new OpenApiSchemaReference(nameof(SnowflakeId), document);
        }
    }
}

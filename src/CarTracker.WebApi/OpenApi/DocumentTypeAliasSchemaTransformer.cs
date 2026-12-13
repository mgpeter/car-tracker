using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CarTracker.Shared;
using CarTracker.Shared.Serialization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CarTracker.WebApi.OpenApi;

/// <summary>
/// Documents <c>DocumentPatch.type</c> as a nullable <see cref="DocumentType"/>, which the alias converter on it
/// would otherwise blank.
/// </summary>
/// <remarks>
/// The OpenAPI generator cannot see through a custom <c>JsonConverter</c> and emits an empty schema for the
/// property (<c>unknown</c> in the generated client). The converter only adds the retired <c>"Photo"</c> on the
/// way in, so the documented shape is the plain nullable enum reference it had before: narrow the document,
/// keep the server lenient, the same direction as <see cref="NumericTypeSchemaTransformer"/>.
/// </remarks>
public sealed class DocumentTypeAliasSchemaTransformer : IOpenApiSchemaTransformer
{
    public async Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (!CarriesAlias(context.JsonPropertyInfo)) return;

        // The generator's own schema for the enum carries its component id, so it is written as a $ref to
        // DocumentType like every other use, rather than inlined.
        var documentType = await context.GetOrCreateSchemaAsync(typeof(DocumentType), cancellationToken: cancellationToken);
        schema.OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null }, documentType];
    }

    // Matched on the attribute rather than JsonPropertyInfo.CustomConverter, which on a DocumentType? property
    // is the nullable wrapper System.Text.Json builds around the converter.
    private static bool CarriesAlias(JsonPropertyInfo? property) =>
        property?.AttributeProvider?.GetCustomAttributes(typeof(JsonConverterAttribute), inherit: false)
            .OfType<JsonConverterAttribute>()
            .Any(attribute => attribute.ConverterType == typeof(DocumentTypeAliasJsonConverter)) == true;
}

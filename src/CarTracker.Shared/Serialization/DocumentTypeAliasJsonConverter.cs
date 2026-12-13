using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarTracker.Shared.Serialization;

/// <summary>
/// Reads the retired <c>"Photo"</c> as <see cref="DocumentType.ConditionPhoto"/> and leaves every other value to
/// the host's own <see cref="DocumentType"/> converter (strings on the web API).
/// </summary>
/// <remarks>
/// <para>
/// Applied to <c>DocumentPatch.Type</c> only, never registered on the options: a custom converter on the type
/// would replace the enum schema of every response that carries a <see cref="DocumentType"/>, and the OpenAPI
/// generator cannot see through one (see <c>RoundingDecimalJsonConverter</c>). On the one property it is a
/// request-only concern, and <c>api-contract/v1.json</c> still lists <c>ConditionPhoto</c> as the only name.
/// </para>
/// <para>
/// Writes delegate unchanged, so the alias never appears in anything the server sends.
/// </para>
/// </remarks>
public sealed class DocumentTypeAliasJsonConverter : JsonConverter<DocumentType>
{
    public override DocumentType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && DocumentTypeNames.TryResolveAlias(reader.GetString(), out var aliased))
            return aliased;

        return HostConverter(options).Read(ref reader, typeToConvert, options);
    }

    public override void Write(Utf8JsonWriter writer, DocumentType value, JsonSerializerOptions options) =>
        HostConverter(options).Write(writer, value, options);

    // Options.GetConverter ignores property attributes, so this is the converter the host registered (or the
    // default numeric one), never this class again.
    private static JsonConverter<DocumentType> HostConverter(JsonSerializerOptions options) =>
        (JsonConverter<DocumentType>)options.GetConverter(typeof(DocumentType));
}

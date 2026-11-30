using System.Text.Json;
using System.Text.Json.Serialization;
using Cdax.Core;

namespace Cdax.Kodo;

/// <summary>Writes a <see cref="Principal"/> as its <c>kind:id</c> text and reads it back, throwing <see cref="JsonException"/> on bad text.</summary>
internal sealed class PrincipalJsonConverter : JsonConverter<Principal>
{
    public override Principal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && Principal.TryParse(reader.GetString(), out Principal? principal)
            ? principal
            : throw new JsonException("Not a valid principal.");

    public override void Write(Utf8JsonWriter writer, Principal value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

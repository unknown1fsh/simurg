using System.Text.Json;
using System.Text.Json.Serialization;

namespace SsayCare.Core.Primitives;

public sealed class ActionIdJsonConverter : JsonConverter<ActionId>
{
    public override ActionId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        if (!ActionId.IsValid(value))
        {
            throw new JsonException("Invalid action id.");
        }

        return new ActionId(value!);
    }

    public override void Write(Utf8JsonWriter writer, ActionId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

public sealed class FindingIdJsonConverter : JsonConverter<FindingId>
{
    public override FindingId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        if (!FindingId.IsValid(value))
        {
            throw new JsonException("Invalid finding id.");
        }

        return new FindingId(value!);
    }

    public override void Write(Utf8JsonWriter writer, FindingId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

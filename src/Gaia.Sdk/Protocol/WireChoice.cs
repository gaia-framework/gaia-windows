using System.Text.Json;
using System.Text.Json.Serialization;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Protocol;

/// <summary>A documented JSON union. Inspect Value before reading a particular response shape.</summary>
public interface IWireChoice<TSelf> where TSelf : IWireChoice<TSelf>
{
    JsonElement Value { get; }
    static abstract TSelf FromJson(JsonElement value);
}

internal sealed class WireChoiceConverter<T> : JsonConverter<T> where T : IWireChoice<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        T.FromJson(JsonElement.ParseValue(ref reader));

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => value.Value.WriteTo(writer);
}

internal static class WireChoice
{
    internal static T ReadTagged<T>(JsonElement value, string property, string expected)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(property, out var tag)
            || tag.ValueKind != JsonValueKind.String || tag.GetString() != expected)
            throw new JsonException($"Expected {property} to be {expected}.");
        return value.Deserialize<T>(GaiaJson.Options)!;
    }
}

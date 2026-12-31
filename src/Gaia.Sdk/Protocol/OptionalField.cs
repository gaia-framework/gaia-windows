using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Protocol;

/// <summary>Distinguishes an omitted field from an explicitly supplied JSON null.</summary>
[JsonConverter(typeof(OptionalFieldConverterFactory))]
public readonly record struct OptionalField<T>
{
    public bool IsSpecified { get; }
    public T? Value { get; }

    public OptionalField(T value) => (IsSpecified, Value) = (true, value);
    public static implicit operator OptionalField<T>(T value) => new(value);
}

internal sealed class OptionalFieldConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(OptionalField<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert.GenericTypeArguments))!;

    private sealed class Converter<T> : JsonConverter<OptionalField<T>>
    {
        public override bool HandleNull => true;

        public override OptionalField<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<T>(ref reader, options)!);

        public override void Write(Utf8JsonWriter writer, OptionalField<T> field, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, field.Value, options);
    }
}

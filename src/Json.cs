using System.Text.Json;
using System.Text.Json.Serialization;

namespace TensorAI;

/// <summary>A part of an answer that comes in several kinds. It goes back to the server exactly as it came.</summary>
public abstract class Part
{
    /// <summary>The JSON it came from, with any fields that aren't properties here.</summary>
    public JsonElement Json { get; internal set; }

    /// <summary>Which kind it is.</summary>
    public string Type => Text("type");

    internal string Text(string name) => Get(name) is { ValueKind: JsonValueKind.String } value ? value.GetString()! : "";
    internal int Number(string name) => Get(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : 0;
    internal T? Read<T>(string name) where T : class => Get(name) is { ValueKind: JsonValueKind.Object or JsonValueKind.Array } value ? value.Deserialize<T>(JsonSettings.Options) : null;

    private JsonElement? Get(string name) => Json.ValueKind == JsonValueKind.Object && Json.TryGetProperty(name, out var value) ? value : null;

    /// <inheritdoc/>
    public override string ToString() => Json.ToString();
}

internal class PartConverter : JsonConverterFactory
{
    public override bool CanConvert(Type type) => type.IsSubclassOf(typeof(Part));
    public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) => (JsonConverter)Activator.CreateInstance(typeof(Of<>).MakeGenericType(type))!;

    private class Of<T> : JsonConverter<T> where T : Part, new()
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new() { Json = JsonElement.ParseValue(ref reader) };
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => value.Json.WriteTo(writer);
    }
}

internal static class JsonSettings
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, false) },
    };
}

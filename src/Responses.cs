using System.Text.Json.Serialization;

namespace TensorAI;

/// <summary>What to send to the Responses API.</summary>
public record ResponseRequest
{
    /// <summary>Such as "qwen3.5-9b".</summary>
    public required string Model { get; init; }
    /// <summary>Text, or a list of items to continue a conversation or return a function's result.</summary>
    public required Input Input { get; init; }
    /// <summary>What the model should keep in mind.</summary>
    public string? Instructions { get; init; }
    /// <summary>The longest answer, thinking included.</summary>
    public int? MaxOutputTokens { get; init; }
    /// <summary>The most tool calls in one answer.</summary>
    public int? MaxToolCalls { get; init; }
    /// <summary>How much the model thinks.</summary>
    public Reasoning? Reasoning { get; init; }
    /// <summary>The form of the answer, such as <see cref="TextOptions.JsonSchema"/>.</summary>
    public TextOptions? Text { get; init; }
    /// <summary>What the model may use.</summary>
    public IReadOnlyList<Tool>? Tools { get; init; }
    /// <summary>"auto", "none", "required", or an object that names a tool.</summary>
    public object? ToolChoice { get; init; }
    /// <summary>Whether the model may ask for several calls at once.</summary>
    public bool? ParallelToolCalls { get; init; }
    /// <summary>How varied the answers are.</summary>
    public double? Temperature { get; init; }
    /// <summary>Another way to set how varied the answers are.</summary>
    public double? TopP { get; init; }
    /// <summary>How many of the likeliest tokens to list.</summary>
    public int? TopLogprobs { get; init; }
    /// <summary>More details to add to the answer.</summary>
    public IReadOnlyList<string>? Include { get; init; }
    /// <summary>Your own notes.</summary>
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }
    /// <summary>Whether the server keeps the answer.</summary>
    public bool? Store { get; init; }
    /// <summary>Options that aren't in the OpenAI spec, such as vLLM's own.</summary>
    [JsonExtensionData] public Dictionary<string, object>? Extra { get; init; }
}

/// <summary>A conversation. Text turns into a message from the user.</summary>
public class Input : List<Item>
{
    /// <summary>Makes a message from the user.</summary>
    public static implicit operator Input(string text) => [Item.User(text)];
}

/// <summary>How much the model thinks.</summary>
public record Reasoning(Effort Effort);

/// <summary>How much the model thinks.</summary>
public enum Effort
{
    /// <summary>Not at all.</summary>
    None,
    /// <summary>As little as it can.</summary>
    Minimal,
    /// <summary>A little.</summary>
    Low,
    /// <summary>A fair amount.</summary>
    Medium,
    /// <summary>A lot.</summary>
    High,
    /// <summary>Even more.</summary>
    Xhigh,
    /// <summary>As much as it can.</summary>
    Max,
}

/// <summary>The form of the answer.</summary>
public record TextOptions(object Format)
{
    /// <summary>Makes the answer JSON that fits a schema.</summary>
    public static TextOptions JsonSchema(string name, object schema) => new(new { type = "json_schema", name, schema, strict = true });
}

/// <summary>Something the model may use.</summary>
[JsonConverter(typeof(PartConverter))]
public sealed class Tool : Part
{
    /// <summary>A function of yours that the model can ask to call.</summary>
    /// <param name="name">What the model calls it by.</param>
    /// <param name="description">Tells the model when to use it.</param>
    /// <param name="parameters">A JSON schema.</param>
    public static Tool Function(string name, string description, object parameters) => Of(new { type = "function", name, description, parameters, strict = true });

    /// <summary>Lets the model search the web.</summary>
    public static Tool WebSearch() => Of(new { type = "web_search" });

    /// <summary>Any other tool, or one with more options, as an object that becomes its JSON.</summary>
    public static Tool Of(object json) => new() { Json = System.Text.Json.JsonSerializer.SerializeToElement(json) };
}

/// <summary>The answer.</summary>
public record Response
{
    /// <summary>The answer's ID.</summary>
    public string Id { get; init; } = "";
    /// <summary>When it was made, in Unix time.</summary>
    public double CreatedAt { get; init; }
    /// <summary>completed, incomplete, failed or in_progress.</summary>
    public string? Status { get; init; }
    /// <summary>The model that answered.</summary>
    public string Model { get; init; } = "";
    /// <summary>Messages, thinking and calls, in order.</summary>
    public IReadOnlyList<Item> Output { get; init; } = [];
    /// <summary>The tokens used.</summary>
    public ResponseUsage? Usage { get; init; }
    /// <summary>Why the answer failed.</summary>
    public ResponseError? Error { get; init; }
    /// <summary>Why the answer was cut short.</summary>
    public IncompleteDetails? IncompleteDetails { get; init; }

    /// <summary>The answer as plain text, without thinking or calls.</summary>
    [JsonIgnore]
    public string OutputText => string.Concat(Output.Where(item => item.Type == "message").SelectMany(item => item.Content).Where(part => part.Type == "output_text").Select(part => part.Text));

    /// <summary>The calls the model asks for.</summary>
    [JsonIgnore]
    public IEnumerable<Item> FunctionCalls => Output.Where(item => item.Type == "function_call");
}

/// <summary>The tokens an answer used.</summary>
public record ResponseUsage(long InputTokens, InputTokensDetails? InputTokensDetails, long OutputTokens, OutputTokensDetails? OutputTokensDetails, long TotalTokens);

/// <summary>What the input tokens were.</summary>
public record InputTokensDetails(long CachedTokens);

/// <summary>What the output tokens were.</summary>
public record OutputTokensDetails(long ReasoningTokens);

/// <summary>Why an answer failed.</summary>
public record ResponseError(string Code, string Message);

/// <summary>Why an answer was cut short.</summary>
public record IncompleteDetails(string? Reason);

/// <summary>A step of an answer or a conversation: a message, reasoning, a function_call, a web_search_call, or a newer type.</summary>
[JsonConverter(typeof(PartConverter))]
public sealed class Item : Part
{
    /// <summary>The item's ID.</summary>
    public string Id => Text("id");
    /// <summary>For messages: who wrote it.</summary>
    public string Role => Text("role");
    /// <summary>completed, incomplete or in_progress.</summary>
    public string Status => Text("status");
    /// <summary>For messages and reasoning: their parts.</summary>
    public IReadOnlyList<Content> Content => Read<List<Content>>("content") ?? [];
    /// <summary>For function calls: the ID to return the result with.</summary>
    public string CallId => Text("call_id");
    /// <summary>For function calls: the function.</summary>
    public string Name => Text("name");
    /// <summary>For function calls: the arguments, as JSON.</summary>
    public string Arguments => Text("arguments");

    /// <summary>Something the user says.</summary>
    public static Item User(string text) => Message("user", text);

    /// <summary>An instruction to the model.</summary>
    public static Item System(string text) => Message("system", text);

    /// <summary>What a function gave for the call with this ID.</summary>
    public static Item FunctionOutput(string callId, string output) => Of(new { type = "function_call_output", call_id = callId, output });

    /// <summary>Any other item, as an object that becomes its JSON.</summary>
    public static Item Of(object json) => new() { Json = global::System.Text.Json.JsonSerializer.SerializeToElement(json) };

    private static Item Message(string role, string text) => Of(new { type = "message", role, content = new[] { new { type = "input_text", text } } });
}

/// <summary>A part of a message: output_text, refusal or reasoning_text.</summary>
[JsonConverter(typeof(PartConverter))]
public sealed class Content : Part
{
    /// <summary>The text.</summary>
    public new string Text => base.Text("text");
    /// <summary>Why the model won't answer.</summary>
    public string Refusal => base.Text("refusal");
    /// <summary>The sources of the text.</summary>
    public IReadOnlyList<Annotation> Annotations => Read<List<Annotation>>("annotations") ?? [];
    /// <summary>How likely each token was, if you asked.</summary>
    public IReadOnlyList<Logprob> Logprobs => Read<List<Logprob>>("logprobs") ?? [];
}

/// <summary>A source for part of the text, when its type is url_citation.</summary>
[JsonConverter(typeof(PartConverter))]
public sealed class Annotation : Part
{
    /// <summary>The page.</summary>
    public string Url => Text("url");
    /// <summary>The page's title.</summary>
    public string Title => Text("title");
    /// <summary>Where the part of the text starts.</summary>
    public int StartIndex => Number("start_index");
    /// <summary>Where the part of the text ends.</summary>
    public int EndIndex => Number("end_index");
}

/// <summary>How likely a token was, and which others were.</summary>
public record Logprob(string Token, [property: JsonPropertyName("logprob")] double Value, IReadOnlyList<Logprob>? TopLogprobs);

/// <summary>One step of a streamed answer. The one with the answer's text is response.output_text.delta.</summary>
[JsonConverter(typeof(PartConverter))]
public sealed class ResponseEvent : Part
{
    /// <summary>In events that end in .delta: the next piece.</summary>
    public string Delta => Text("delta");
    /// <summary>The item that the event is about.</summary>
    public string ItemId => Text("item_id");
    /// <summary>The item's place in the output.</summary>
    public int OutputIndex => Number("output_index");
    /// <summary>In response.function_call_arguments.done: the arguments, as JSON.</summary>
    public string Arguments => Text("arguments");
    /// <summary>In response.output_item.added and .done: the item.</summary>
    public Item? Item => Read<Item>("item");
    /// <summary>In events about the whole answer, such as response.completed: the answer.</summary>
    public Response? Response => Read<Response>("response");
}

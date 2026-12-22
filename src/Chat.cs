using System.Text.Json.Serialization;

namespace TensorAI;

/// <summary>What to send to Chat Completions.</summary>
public record ChatRequest
{
    /// <summary>Such as "qwen3.5-9b".</summary>
    public required string Model { get; init; }
    /// <summary>The conversation so far.</summary>
    public required IReadOnlyList<Message> Messages { get; init; }
    /// <summary>How much the model thinks.</summary>
    public Effort? ReasoningEffort { get; init; }
    /// <summary>The longest answer, thinking included.</summary>
    public int? MaxCompletionTokens { get; init; }
    /// <summary>The form of the answer, such as new { type = "json_object" }.</summary>
    public object? ResponseFormat { get; init; }
    /// <summary>What the model may use.</summary>
    public IReadOnlyList<ChatTool>? Tools { get; init; }
    /// <summary>"auto", "none", "required", or an object that names a tool.</summary>
    public object? ToolChoice { get; init; }
    /// <summary>Whether the model may ask for several calls at once.</summary>
    public bool? ParallelToolCalls { get; init; }
    /// <summary>Lets the model search the web.</summary>
    public object? WebSearchOptions { get; init; }
    /// <summary>How varied the answers are.</summary>
    public double? Temperature { get; init; }
    /// <summary>Another way to set how varied the answers are.</summary>
    public double? TopP { get; init; }
    /// <summary>Makes words that already came up less likely.</summary>
    public double? PresencePenalty { get; init; }
    /// <summary>Makes words less likely the more they came up.</summary>
    public double? FrequencyPenalty { get; init; }
    /// <summary>Makes tokens more or less likely.</summary>
    public IReadOnlyDictionary<string, double>? LogitBias { get; init; }
    /// <summary>Whether to say how likely each token was.</summary>
    public bool? Logprobs { get; init; }
    /// <summary>How many of the likeliest tokens to list.</summary>
    public int? TopLogprobs { get; init; }
    /// <summary>The same seed gives more similar answers.</summary>
    public long? Seed { get; init; }
    /// <summary>Texts that end the answer.</summary>
    public IReadOnlyList<string>? Stop { get; init; }
    /// <summary>Can add the token counts to the end of a stream.</summary>
    public StreamOptions? StreamOptions { get; init; }
    /// <summary>Options that aren't in the OpenAI spec, such as vLLM's own.</summary>
    [JsonExtensionData] public Dictionary<string, object>? Extra { get; init; }
}

/// <summary>Can add the token counts to the end of a stream.</summary>
public record StreamOptions(bool IncludeUsage);

/// <summary>A function of yours that the model can ask to call.</summary>
public record ChatTool(ChatFunction Function)
{
    /// <summary>Always "function".</summary>
    public string Type => "function";
}

/// <summary>A function of yours. Parameters is a JSON schema.</summary>
public record ChatFunction(string Name, string Description, object Parameters, bool Strict = true);

/// <summary>One turn of a chat. The role is system, user, assistant or tool.</summary>
public record Message(string Role, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Content)
{
    /// <summary>Why the model won't answer.</summary>
    public string? Refusal { get; init; }
    /// <summary>The calls the model asks for.</summary>
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }
    /// <summary>For the tool role: the call this is a result of.</summary>
    public string? ToolCallId { get; init; }
}

/// <summary>A function the model wants called.</summary>
public record ToolCall(string Id, string Type, CalledFunction Function);

/// <summary>The function and its arguments, as JSON.</summary>
public record CalledFunction(string? Name, string? Arguments);

/// <summary>The answer.</summary>
public record ChatCompletion(string Id, long Created, string Model, IReadOnlyList<Choice> Choices, ChatUsage? Usage);

/// <summary>One of the answers. The finish reason is stop, length, tool_calls or content_filter.</summary>
public record Choice(int Index, Message Message, string FinishReason, ChatLogprobs? Logprobs);

/// <summary>How likely each token was.</summary>
public record ChatLogprobs(IReadOnlyList<Logprob>? Content);

/// <summary>The tokens an answer used.</summary>
public record ChatUsage(long PromptTokens, long CompletionTokens, long TotalTokens, OutputTokensDetails? CompletionTokensDetails);

/// <summary>One part of a streamed answer. Choices is empty in the one that only has the usage.</summary>
public record ChatChunk(string Id, long Created, string Model, IReadOnlyList<ChunkChoice> Choices, ChatUsage? Usage);

/// <summary>The next part of one of the answers.</summary>
public record ChunkChoice(int Index, Delta Delta, string? FinishReason, ChatLogprobs? Logprobs);

/// <summary>What's new.</summary>
public record Delta(string? Role, string? Content, string? Refusal, IReadOnlyList<ToolCallPart>? ToolCalls);

/// <summary>A piece of a call. Join the arguments of the parts that share an index.</summary>
public record ToolCallPart(int Index, string? Id, CalledFunction? Function);

/// <summary>Something the server can run.</summary>
public record Model(string Id, long Created, string OwnedBy);

internal record ModelList(IReadOnlyList<Model> Data);

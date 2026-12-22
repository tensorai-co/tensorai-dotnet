using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TensorAI;

/// <summary>Calls the API. Use one client for all requests; it can run many at once.</summary>
public class TensorAIClient
{
    private const string DefaultUrl = "https://api.tensorai.co/v1";
    // The API never redirects, so a redirect is a mistake in the address.
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };

    private readonly string? key;
    private readonly HttpClient http;
    private readonly TimeSpan timeout;
    private readonly int maxRetries;
    private readonly IReadOnlyDictionary<string, string> headers;

    /// <summary>Uses TENSORAI_API_KEY and TENSORAI_BASE_URL for what you leave out.</summary>
    /// <param name="apiKey">Your API key.</param>
    /// <param name="baseUrl">Any server that follows the OpenAI API specification, such as http://localhost:8000/v1. Without a path, /v1 is added.</param>
    /// <param name="timeout">The longest wait for an answer to start. The default is 10 minutes.</param>
    /// <param name="maxRetries">How often a failed request is sent again.</param>
    /// <param name="headers">Sent with every request.</param>
    /// <param name="httpClient">Replaces the built-in one. Its own timeout applies too.</param>
    public TensorAIClient(string? apiKey = null, string? baseUrl = null, TimeSpan? timeout = null, int maxRetries = 2, IReadOnlyDictionary<string, string>? headers = null, HttpClient? httpClient = null)
    {
        key = Setting(apiKey, "TENSORAI_API_KEY");
        BaseUrl = (Setting(baseUrl, "TENSORAI_BASE_URL") ?? DefaultUrl).TrimEnd('/');
        if (key == null && BaseUrl == DefaultUrl) throw new TensorAIException("No API key. Set TENSORAI_API_KEY, or pass apiKey.", "no_api_key");
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
            throw new TensorAIException($"The base URL must look like http://localhost:8000/v1, not \"{BaseUrl}\".", "invalid_base_url");
        if (address.AbsolutePath == "/") BaseUrl += "/v1";
        if (key != null && !key.All(letter => letter is > ' ' and <= '~')) throw new TensorAIException("The API key has characters it can't have.", "invalid_header");
        this.timeout = timeout ?? TimeSpan.FromMinutes(10);
        this.maxRetries = maxRetries;
        this.headers = headers ?? new Dictionary<string, string>();
        http = httpClient ?? Shared;
        Responses = new(this);
        Chat = new(this);
        Models = new(this);
    }

    /// <summary>Where requests go.</summary>
    public string BaseUrl { get; }
    /// <summary>Answers, with thinking, tools and web search.</summary>
    public Responses Responses { get; }
    /// <summary>Chat Completions, the older format.</summary>
    public Chat Chat { get; }
    /// <summary>What the server can run.</summary>
    public Models Models { get; }

    private static string? Setting(string? own, string name)
    {
        var value = string.IsNullOrWhiteSpace(own) ? Environment.GetEnvironmentVariable(name) : own;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Sends a request, and again if that may help. Hands the answer's body to <paramref name="read"/>.</summary>
    private async Task<T> Send<T>(HttpMethod method, string path, JsonNode? body, Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken cancel)
    {
        for (var attempt = 0; ; attempt++)
        {
            var wait = TimeSpan.FromSeconds(Math.Min(0.5 * Math.Pow(2, attempt), 8) * (0.75 + Random.Shared.NextDouble() / 2));
            TensorAIException error;
            using var late = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            late.CancelAfter(timeout);
            try
            {
                using var request = new HttpRequestMessage(method, BaseUrl + path);
                request.Headers.UserAgent.Add(new("tensorai-dotnet", typeof(TensorAIClient).Assembly.GetName().Version!.ToString(3)));
                if (key != null) request.Headers.Authorization = new("Bearer", key);
                foreach (var (name, value) in headers) request.Headers.Add(name, value);
                if (body != null) request.Content = JsonContent.Create(body);
                var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, late.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return await read(response, late.Token).ConfigureAwait(false);
                using (response)
                {
                    error = TensorAIException.From((int)response.StatusCode, await response.Content.ReadAsStringAsync(late.Token).ConfigureAwait(false));
                    if (response.Headers.RetryAfter?.Delta is { } delta) wait = delta;
                }
            }
            catch (OperationCanceledException problem) when (!cancel.IsCancellationRequested) { throw TensorAIException.Late(problem); }
            catch (Exception problem) when (problem is HttpRequestException or IOException) { error = TensorAIException.Broken(problem); }
            if (attempt >= maxRetries || wait > TimeSpan.FromMinutes(1) || !(error.Code == "connection_failed" || error.Status is 408 or 429 or >= 500)) throw error;
            await Task.Delay(wait, cancel).ConfigureAwait(false);
        }
    }

    internal Task<T> Get<T>(HttpMethod method, string path, string shape, object? body, CancellationToken cancel) =>
        Send(method, path, Encode(body), async (response, late) =>
        {
            using (response) return Decode<T>(await response.Content.ReadAsStringAsync(late).ConfigureAwait(false), shape);
        }, cancel);

    /// <summary>Yields each event of the answer, up to its last.</summary>
    /// <param name="path">Where to send it.</param>
    /// <param name="shape">What each event must look like.</param>
    /// <param name="body">The request.</param>
    /// <param name="last">Whether an event ends the answer. Its exception comes after the event.</param>
    /// <param name="cancel">Stops the stream.</param>
    internal async IAsyncEnumerable<T> Stream<T>(string path, string shape, object body, Func<T, (bool, TensorAIException?)> last, [EnumeratorCancellation] CancellationToken cancel)
    {
        var json = Encode(body)!;
        json["stream"] = true;
        using var response = await Send(HttpMethod.Post, path, json, (response, _) => Task.FromResult(response), cancel).ConfigureAwait(false);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false), Encoding.UTF8);
        var data = new List<string>();
        while (true)
        {
            var line = await ReadLine(reader, cancel).ConfigureAwait(false) ?? throw new TensorAIException("The stream ended before the answer was complete.", "stream_ended");
            if (line.StartsWith("data:", StringComparison.Ordinal)) data.Add(line[(line.StartsWith("data: ", StringComparison.Ordinal) ? 6 : 5)..]);
            if (line != "" || data.Count == 0) continue;
            var text = string.Join('\n', data);
            data.Clear();
            if (text == "[DONE]") yield break;
            if (Failure(text) is { } failure) throw failure;
            var item = Decode<T>(text, shape);
            yield return item;
            var (done, error) = last(item);
            if (error != null) throw error;
            if (done) yield break;
        }
    }

    private static async Task<string?> ReadLine(StreamReader reader, CancellationToken cancel)
    {
        try { return await reader.ReadLineAsync(cancel).ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException or IOException) { throw TensorAIException.Broken(error); }
    }

    /// <summary>The error in an event, or in {"error": …}, which a server may send in place of one.</summary>
    private static TensorAIException? Failure(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (json.RootElement.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null) return TensorAIException.From(error);
            return json.RootElement.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "error" ? TensorAIException.From(json.RootElement) : null;
        }
        catch (JsonException) { return null; }
    }

    private static JsonNode? Encode(object? body) => body == null ? null : JsonSerializer.SerializeToNode(body, JsonSettings.Options);

    private static T Decode<T>(string text, string shape)
    {
        string problem;
        Exception? inner = null;
        try
        {
            using var json = JsonDocument.Parse(text);
            if (Spec.Check(json.RootElement, shape) is not { } wrong) return json.RootElement.Deserialize<T>(JsonSettings.Options)!;
            problem = wrong;
        }
        catch (JsonException error) { (problem, inner) = (error.Path == null ? "it isn't JSON" : $"{error.Path.TrimStart('$', '.')} has the wrong type", error); }
        throw new TensorAIException($"The answer doesn't follow the OpenAI API specification: {problem}.", "invalid_response", inner: inner);
    }
}

/// <summary>The Responses API.</summary>
public class Responses
{
    private readonly TensorAIClient client;
    internal Responses(TensorAIClient client) => this.client = client;

    /// <summary>Returns the whole answer at once.</summary>
    public async Task<Response> CreateAsync(ResponseRequest request, CancellationToken cancellationToken = default)
    {
        var response = await client.Get<Response>(HttpMethod.Post, "/responses", "response", request, cancellationToken).ConfigureAwait(false);
        return Failure(response) is { } error ? throw error : response;
    }

    /// <summary>Returns the answer's events as they come.</summary>
    public IAsyncEnumerable<ResponseEvent> StreamAsync(ResponseRequest request, CancellationToken cancellationToken = default) =>
        client.Stream<ResponseEvent>("/responses", "event", request, item => item.Type switch
        {
            "response.completed" or "response.incomplete" => (true, null),
            "response.failed" => (true, Failure(item.Response!)),
            _ => (false, null),
        }, cancellationToken);

    private static TensorAIException? Failure(Response response) =>
        response.Error is { } error ? new(error.Message, error.Code) : response.Status == "failed" ? new("The answer failed.", "server_error") : null;
}

/// <summary>Chat Completions, the older format.</summary>
public class Chat
{
    internal Chat(TensorAIClient client) => Completions = new(client);

    /// <summary>The Chat Completions API.</summary>
    public Completions Completions { get; }
}

/// <summary>The Chat Completions API.</summary>
public class Completions
{
    private readonly TensorAIClient client;
    internal Completions(TensorAIClient client) => this.client = client;

    /// <summary>Returns the whole answer at once.</summary>
    public Task<ChatCompletion> CreateAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        client.Get<ChatCompletion>(HttpMethod.Post, "/chat/completions", "completion", request, cancellationToken);

    /// <summary>Returns the answer's parts as they come.</summary>
    public IAsyncEnumerable<ChatChunk> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        client.Stream<ChatChunk>("/chat/completions", "chunk", request, _ => (false, null), cancellationToken);
}

/// <summary>What the server can run.</summary>
public class Models
{
    private readonly TensorAIClient client;
    internal Models(TensorAIClient client) => this.client = client;

    /// <summary>Every model.</summary>
    public async Task<IReadOnlyList<Model>> ListAsync(CancellationToken cancellationToken = default) =>
        (await client.Get<ModelList>(HttpMethod.Get, "/models", "models", null, cancellationToken).ConfigureAwait(false)).Data;

    /// <summary>One model.</summary>
    public Task<Model> GetAsync(string id, CancellationToken cancellationToken = default) =>
        client.Get<Model>(HttpMethod.Get, "/models/" + Uri.EscapeDataString(id), "model", null, cancellationToken);
}

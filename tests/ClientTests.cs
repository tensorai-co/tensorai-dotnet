using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace TensorAI.Tests;

public sealed class ClientTests : IDisposable
{
    private const string Text = """{"type":"output_text","text":"Hello 🌊","annotations":[],"logprobs":[]}""";
    private const string Answer = """{"id":"msg_1","type":"message","status":"completed","role":"assistant","content":[""" + Text + "]}";
    private const string Failed = """{"id":"r","object":"response","created_at":1,"status":"failed","model":"m","output":[],"error":{"code":"server_error","message":"Broke."}}""";
    private static readonly ResponseRequest Question = new() { Model = "m", Input = "Hello" };

    private readonly TcpListener server = new(IPAddress.Loopback, 0);
    private readonly List<(string Line, string Head, JsonNode? Body)> sent = [];
    private (int Status, string Body)[] replies = [];
    private string Address => $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
    private TensorAIClient Client => new("test-key", Address);

    public ClientTests()
    {
        // Someone who also uses OpenAI has these set. None may ever be sent.
        foreach (var name in new[] { "API_KEY", "ORG_ID", "PROJECT_ID", "CUSTOM_HEADERS" }) Environment.SetEnvironmentVariable("OPENAI_" + name, "X-Secret: theirs");
        Environment.SetEnvironmentVariable("OPENAI_BASE_URL", "http://127.0.0.1:1/theirs");
        server.Start();
        _ = Serve();
    }

    public void Dispose() => server.Stop();

    /// <summary>Answers each request with the next reply (the last one repeats) and records what was sent.</summary>
    private async Task Serve()
    {
        while (true)
        {
            TcpClient client;
            try { client = await server.AcceptTcpClientAsync(); } catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    var stream = client.GetStream();
                    var bytes = new List<byte>();
                    while (!Encoding.ASCII.GetString([.. bytes.TakeLast(4)]).Equals("\r\n\r\n")) bytes.Add((byte)stream.ReadByte());
                    var head = Encoding.UTF8.GetString([.. bytes]);
                    var body = head.Contains("chunked") ? ReadChunks(stream) : ReadExactly(stream, Length(head));
                    var (status, text) = replies[Math.Min(sent.Count, replies.Length - 1)];
                    sent.Add((head[..head.IndexOf(" HTTP")], head, body == "" ? null : JsonNode.Parse(body)));
                    await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {status} X\r\nRetry-After: 0\r\nConnection: close\r\n\r\n"));
                    foreach (var part in Encoding.UTF8.GetBytes(text)) stream.WriteByte(part); // One byte at a time, as a slow network might.
                }
                catch (IOException) { } // The client had enough.
            }
        }
    }

    private static int Length(string head) => head.Split("\r\n").Where(line => line.StartsWith("Content-Length: ")).Select(line => int.Parse(line[16..])).FirstOrDefault();

    private static string ReadExactly(Stream stream, int length)
    {
        var buffer = new byte[length];
        stream.ReadExactly(buffer);
        return Encoding.UTF8.GetString(buffer);
    }

    private static string ReadChunks(Stream stream)
    {
        var whole = new StringBuilder();
        while (true)
        {
            var size = "";
            while (!size.EndsWith("\r\n")) size += (char)stream.ReadByte();
            var part = ReadExactly(stream, Convert.ToInt32(size.Trim(), 16) + 2)[..^2];
            if (part == "") return whole.ToString();
            whole.Append(part);
        }
    }

    private void Reply(params string[] bodies) => Reply([.. bodies.Select(body => (200, body))]);

    private void Reply(params (int, string)[] all)
    {
        sent.Clear();
        replies = all;
    }

    private static string Response(params string[] output) =>
        $$$"""{"id":"resp_1","object":"response","created_at":1,"status":"completed","model":"m","error":null,"incomplete_details":null,"output":[{{{string.Join(",", output)}}}],"usage":{"input_tokens":5,"input_tokens_details":{"cached_tokens":0},"output_tokens":7,"output_tokens_details":{"reasoning_tokens":3},"total_tokens":12}}""";

    private static string Event(string type, string fields = "") => $$"""data: {"type":"{{type}}","sequence_number":1{{(fields == "" ? "" : "," + fields)}}}""" + "\n\n";
    private static string Delta(string text) => Event("response.output_text.delta", $"\"item_id\":\"msg_1\",\"output_index\":0,\"content_index\":0,\"delta\":\"{text}\"");

    private static async Task<TensorAIException> Fails(string? code, string words, Func<Task> run)
    {
        var error = await Assert.ThrowsAsync<TensorAIException>(run);
        Assert.Equal(code, error.Code);
        Assert.Contains(words, error.Message);
        return error;
    }

    [Fact]
    public async Task Answers()
    {
        Reply(Response("""{"id":"rs_1","type":"reasoning","summary":[],"content":[{"type":"reasoning_text","text":"Hmm"}]}""", Answer));
        var answer = await Client.Responses.CreateAsync(Question with { Reasoning = new(Effort.High), Extra = new() { ["top_k"] = 5 } });
        Assert.Equal("Hello 🌊", answer.OutputText);
        Assert.Equal("Hmm", answer.Output[0].Content[0].Text);
        Assert.Equal(3, answer.Usage!.OutputTokensDetails!.ReasoningTokens);

        var (line, head, body) = sent[0];
        Assert.Equal("POST /v1/responses", line);
        Assert.Contains("Authorization: Bearer test-key\r\n", head);
        Assert.Contains("User-Agent: tensorai-dotnet/0.1.0\r\n", head);
        Assert.Equal("""{"model":"m","input":[{"type":"message","role":"user","content":[{"type":"input_text","text":"Hello"}]}],"reasoning":{"effort":"high"},"top_k":5}""", body!.ToJsonString());
        Assert.DoesNotContain("openai", head, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("theirs", head);
    }

    [Fact]
    public async Task Streams()
    {
        Reply(": keep-alive\n\nevent: x\r\n" + Delta("Hello ") + Delta("🌊") + Event("response.new_kind", "\"delta\":{\"a\":1}") + Event("response.completed", "\"response\":" + Response(Answer)));
        var (text, whole) = ("", "");
        await foreach (var item in Client.Responses.StreamAsync(Question))
        {
            if (item.Type == "response.output_text.delta") text += item.Delta;
            whole = item.Response?.OutputText;
        }
        Assert.Equal("Hello 🌊", text);
        Assert.Equal(text, whole);
        Assert.True((bool)sent[0].Body!["stream"]!);
    }

    [Fact] // vLLM and llama.cpp leave these details out.
    public async Task ReadsLocalEngines()
    {
        var end = Response(Answer.Replace("\"logprobs\":[]", "\"logprobs\":null")).Replace("\"output_tokens_details\":{\"reasoning_tokens\":3},", "");
        Reply("""data: {"type":"response.created","response":{"id":"r","object":"response","status":"in_progress"}}""" + "\n\n" + $$"""data: {"type":"response.completed","response":{{end}}}""" + "\n\n");
        var texts = new List<string>();
        await foreach (var item in Client.Responses.StreamAsync(Question)) texts.Add(item.Response!.OutputText);
        Assert.Equal(["", "Hello 🌊"], texts);
    }

    [Fact]
    public async Task CallsFunctions()
    {
        var call = """{"id":"fc_1","type":"function_call","status":"completed","call_id":"call_1","name":"get_weather","arguments":"{\"city\":\"Paris\"}","their_own":1}""";
        Reply(Response(call), Response(Answer));
        Input input = "Weather?";
        var answer = await Client.Responses.CreateAsync(new() { Model = "m", Input = input, Tools = [Tool.Function("get_weather", "", new { type = "object" })] });
        var asked = Assert.Single(answer.FunctionCalls);
        Assert.Equal(("get_weather", """{"city":"Paris"}"""), (asked.Name, asked.Arguments));
        await Client.Responses.CreateAsync(new() { Model = "m", Input = [.. input, .. answer.Output, Item.FunctionOutput(asked.CallId, "Sunny")] });
        var want = JsonNode.Parse($$"""[{"type":"message","role":"user","content":[{"type":"input_text","text":"Weather?"}]},{{call}},{"type":"function_call_output","call_id":"call_1","output":"Sunny"}]""");
        Assert.True(JsonNode.DeepEquals(want, sent[1].Body!["input"]), sent[1].Body!.ToJsonString());
        Assert.Equal("""[{"type":"function","name":"get_weather","description":"","parameters":{"type":"object"},"strict":true}]""", sent[0].Body!["tools"]!.ToJsonString());
    }

    [Fact]
    public async Task SearchesTheWeb()
    {
        var cited = Answer.Replace("[],", """[{"type":"url_citation","start_index":0,"end_index":4,"url":"https://nasa.gov","title":"NASA"}],""");
        Reply(Response("""{"id":"ws_1","type":"web_search_call","status":"completed","action":{"type":"search"}}""", """{"type":"a_new_kind","status":7}""", cited));
        var answer = await Client.Responses.CreateAsync(Question with { Tools = [Tool.WebSearch()] });
        Assert.Equal("a_new_kind", answer.Output[1].Type);
        var source = answer.Output[2].Content[0].Annotations[0];
        Assert.Equal(("https://nasa.gov", 4), (source.Url, source.EndIndex));
    }

    [Fact]
    public async Task Chats()
    {
        string Head(string kind, string choice) => $$"""{"id":"chat_1","object":"{{kind}}","created":1,"model":"m","choices":[{{choice}}]}""";
        string Chunk(string text) => "data: " + Head("chat.completion.chunk", $$$"""{"index":0,"delta":{"content":"{{{text}}}"},"finish_reason":null}""") + "\n\n";
        var called = """{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"f","arguments":"{}"}}]},"logprobs":null,"finish_reason":"tool_calls"}""";
        Reply(Head("chat.completion", called), Chunk("Hello") + Chunk(" 🌊") + "data: [DONE]\n\n");
        var ask = new ChatRequest { Model = "m", Messages = [new("user", "Hello")], ReasoningEffort = Effort.Low };
        var answer = await Client.Chat.Completions.CreateAsync(ask);
        Assert.Equal("f", answer.Choices[0].Message.ToolCalls![0].Function.Name);
        Assert.Equal("POST /v1/chat/completions", sent[0].Line);
        Assert.Equal("""{"model":"m","messages":[{"role":"user","content":"Hello"}],"reasoning_effort":"low"}""", sent[0].Body!.ToJsonString());
        var text = "";
        await foreach (var chunk in Client.Chat.Completions.StreamAsync(ask with { Messages = [.. ask.Messages, answer.Choices[0].Message, new("tool", "1") { ToolCallId = "call_1" }] })) text += chunk.Choices[0].Delta.Content;
        Assert.Equal("Hello 🌊", text);
        Assert.Equal("""{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"f","arguments":"{}"}}]}""", sent[1].Body!["messages"]![1]!.ToJsonString());
    }

    [Fact]
    public async Task ListsModels()
    {
        var model = """{"id":"a/b","object":"model","created":1,"owned_by":"us"}""";
        Reply($$"""{"object":"list","data":[{{model}}]}""", model);
        Assert.Equal("a/b", (await Client.Models.ListAsync())[0].Id);
        Assert.Equal("us", (await Client.Models.GetAsync("a/b")).OwnedBy);
        Assert.Equal("GET /v1/models/a%2Fb", sent[1].Line);
    }

    [Fact]
    public async Task Retries()
    {
        var busy = (429, """{"error":{"message":"Slow down.","type":"x","code":"rate_limit_exceeded","param":null}}""");
        Reply(busy, (503, "oops"), (200, Response(Answer)));
        Assert.Equal("Hello 🌊", (await Client.Responses.CreateAsync(Question)).OutputText);
        Assert.Equal(3, sent.Count);
        Reply(busy);
        Assert.Equal(429, (await Fails("rate_limit_exceeded", "Slow down", () => Client.Responses.CreateAsync(Question))).Status);
        Assert.Equal(3, sent.Count);
    }

    [Fact]
    public async Task ExplainsErrors()
    {
        Reply((400, """{"error":{"message":"Bad.","type":"x","code":"invalid_value","param":"input"}}"""));
        var error = await Fails("invalid_value", "Bad. (status 400)", async () => { await foreach (var _ in Client.Responses.StreamAsync(Question)) { } });
        Assert.Equal("input", error.Param);
        Assert.Single(sent);
        Reply((404, "page not found"));
        await Fails(null, "page not found (status 404)", () => Client.Models.ListAsync());
        await Fails("connection_failed", "refused", () => new TensorAIClient(baseUrl: "http://127.0.0.1:1", maxRetries: 0).Models.ListAsync());
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}";
        await Fails("timeout", "too long", () => new TensorAIClient(baseUrl: address, timeout: TimeSpan.FromMilliseconds(30)).Models.ListAsync());
        using var cancel = new CancellationTokenSource(30);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new TensorAIClient(baseUrl: address).Models.ListAsync(cancel.Token));
    }

    [Fact] // Whatever breaks the spec is an error, and never an empty answer.
    public async Task RefusesBrokenAnswers()
    {
        var good = Response(Answer);
        foreach (var (body, problem) in new[]
        {
            ("<html>", "it isn't JSON"),
            ("[]", "the answer should be an object"),
            (good.Replace("\"text\":\"Hello 🌊\"", "\"a\":1"), "output[0].content[0].text is missing"),
            (good.Replace("\"Hello 🌊\"", "7"), "output[0].content[0].text should be text"),
            (good.Replace("\"total_tokens\":12", "\"total_tokens\":\"12\""), "usage.total_tokens should be a number"),
            (good.Replace("\"total_tokens\":12", "\"total_tokens\":1.5"), "usage.total_tokens has the wrong type"),
            (good.Replace("\"output\":", "\"out\":"), "output is missing"),
        })
        {
            Reply(body);
            await Fails("invalid_response", $"specification: {problem}.", () => Client.Responses.CreateAsync(Question));
        }
        Reply(Failed);
        await Fails("server_error", "Broke.", () => Client.Responses.CreateAsync(Question));
    }

    [Fact]
    public async Task RefusesBrokenStreams()
    {
        foreach (var (end, code) in new[]
        {
            ("", "stream_ended"),
            (Event("response.failed", "\"response\":" + Failed), "server_error"),
            ("""data: {"type":"error","sequence_number":2,"code":"x","message":"Broke.","param":null}""" + "\n\n", "x"),
            ("""data: {"error":{"message":"Broke.","code":"y"}}""" + "\n\n", "y"),
            (Event("response.output_text.delta"), "invalid_response"),
        })
        {
            Reply(Delta("Hel") + end);
            var text = "";
            await Fails(code, "", async () => { await foreach (var item in Client.Responses.StreamAsync(Question)) text += item.Delta; });
            Assert.Equal("Hel", text);
        }
    }

    [Fact]
    public async Task UsesAnyAddress()
    {
        foreach (var (path, want) in new[] { ("", "/v1/models"), ("/", "/v1/models"), ("/v1/", "/v1/models"), ("/my/api", "/my/api/models") })
        {
            Reply("""{"object":"list","data":[]}""");
            await new TensorAIClient(baseUrl: Address + path).Models.ListAsync();
            Assert.Equal("GET " + want, sent[0].Line);
            Assert.DoesNotContain("Authorization", sent[0].Head); // A local engine needs no key.
        }
        Assert.Equal("invalid_base_url", Assert.Throws<TensorAIException>(() => new TensorAIClient(baseUrl: "localhost:8000")).Code);
        Assert.Contains("TENSORAI_API_KEY", Assert.Throws<TensorAIException>(() => new TensorAIClient(baseUrl: "https://api.tensorai.co/v1")).Message);
    }
}

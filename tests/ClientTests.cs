using System.ClientModel;
using System.Text.Json;
using OpenAI;
using OpenAI.Chat;
using OpenAI.Responses;
using TensorAI;
using Xunit;

/// <summary>These tests talk to ../tensorai-test-server, which must be running.</summary>
public class ClientTests
{
    const string Answer = "Hello from TensorAI", Model = "qwen3.5-9b";
    static readonly string Server = Environment.GetEnvironmentVariable("TEST_SERVER") ?? "http://127.0.0.1:8787";
    static readonly BinaryData City = BinaryData.FromString("""
        {
          "type": "object",
          "properties": { "city": { "type": "string" }, "population": { "type": "integer" } },
          "required": ["city", "population"],
          "additionalProperties": false
        }
        """);

    public ClientTests()
    {
        Set("TENSORAI_API_KEY", "test-key");
        Set("TENSORAI_BASE_URL", $"{Server}/v1");
        // Someone who also uses OpenAI has these set. The test server refuses a request that carries any of them.
        Set("OPENAI_API_KEY", "key-theirs");
        Set("OPENAI_ADMIN_KEY", "admin-theirs");
        Set("OPENAI_ORG_ID", "org-theirs");
        Set("OPENAI_PROJECT_ID", "project-theirs");
        Set("OPENAI_WEBHOOK_SECRET", "secret-theirs");
        Set("OPENAI_CUSTOM_HEADERS", "X-Secret: header-theirs");
        Set("OPENAI_BASE_URL", "http://127.0.0.1:1/theirs");
    }

    static void Set(string name, string? value) => Environment.SetEnvironmentVariable(name, value);

    static CreateResponseOptions Ask(string input) =>
        new() { Model = Model, InputItems = { ResponseItem.CreateUserMessageItem(input) } };

    static async Task<ResponseResult> Send(CreateResponseOptions options) =>
        await new TensorAIClient().GetResponsesClient().CreateResponseAsync(options);

    [Fact]
    public async Task Answers() => Assert.Equal(Answer, (await Send(Ask("Hello"))).GetOutputText());

    [Fact]
    public async Task SendsOnlyOurSettings()
    {
        await Send(Ask("Hello"));
        using var http = new HttpClient();
        var last = JsonDocument.Parse(await http.GetStringAsync($"{Server}/_last")).RootElement;
        Assert.Equal("/v1/responses", last.GetProperty("path").GetString());
        Assert.Equal("Bearer test-key", last.GetProperty("headers").GetProperty("authorization").GetString());
        Assert.StartsWith($"tensorai-dotnet/{TensorAIClient.Version}", last.GetProperty("headers").GetProperty("user-agent").GetString());
    }

    [Fact]
    public async Task Streams()
    {
        var options = Ask("Hello");
        options.StreamingEnabled = true;
        var text = "";
        await foreach (var update in await new TensorAIClient().GetResponsesClient().CreateResponseStreamingAsync(options))
        {
            if (update is StreamingResponseOutputTextDeltaUpdate delta) text += delta.Delta;
        }
        Assert.Equal(Answer, text);
    }

    [Fact]
    public async Task Thinks()
    {
        var options = Ask("Hello");
        options.ReasoningOptions = new() { ReasoningEffortLevel = ResponseReasoningEffortLevel.High };
        var response = await Send(options);
        Assert.IsAssignableFrom<ReasoningResponseItem>(response.OutputItems[0]);
        Assert.Equal(Answer, response.GetOutputText());
    }

    [Fact]
    public async Task CallsFunctions()
    {
        var options = Ask("Weather?");
        options.Tools.Add(ResponseTool.CreateFunctionTool("get_weather", City, strictModeEnabled: true));
        var call = Assert.IsAssignableFrom<FunctionCallResponseItem>((await Send(options)).OutputItems[0]);
        Assert.Equal("get_weather", call.FunctionName);
        Assert.Equal("""{"city":"Paris"}""", call.FunctionArguments.ToString());
    }

    [Fact]
    public async Task ReturnsJson()
    {
        var options = Ask("Paris");
        options.TextOptions = new() { TextFormat = ResponseTextFormat.CreateJsonSchemaFormat("city", City, jsonSchemaIsStrict: true) };
        var city = JsonDocument.Parse((await Send(options)).GetOutputText()).RootElement;
        Assert.Equal(2100000, city.GetProperty("population").GetInt32());
    }

    [Fact]
    public async Task SearchesTheWeb()
    {
        var options = Ask("News?");
        options.Tools.Add(ResponseTool.CreateWebSearchTool());
        var output = (await Send(options)).OutputItems;
        Assert.IsAssignableFrom<WebSearchCallResponseItem>(output[0]);
        var source = Assert.IsAssignableFrom<UriCitationMessageAnnotation>(Assert.IsAssignableFrom<MessageResponseItem>(output[1]).Content[0].OutputTextAnnotations[0]);
        Assert.Equal("https://nasa.gov/news", source.Uri.ToString());
    }

    [Fact]
    public async Task Chats()
    {
        var chat = new TensorAIClient().GetChatClient(Model);
        ChatCompletion completion = await chat.CompleteChatAsync("Hello");
        Assert.Equal(Answer, completion.Content[0].Text);
        var text = "";
        await foreach (var update in chat.CompleteChatStreamingAsync("Hello"))
        {
            foreach (var part in update.ContentUpdate) text += part.Text;
        }
        Assert.Equal(Answer, text);
    }

    [Fact]
    public async Task ListsModels()
    {
        var models = await new TensorAIClient().GetModelClient().GetModelsAsync();
        Assert.Contains(models.Value, model => model.Id == Model);
    }

    [Fact]
    public async Task Retries() => Assert.Equal(Answer, (await Send(Ask("busy"))).GetOutputText());

    [Fact]
    public async Task ExplainsErrors()
    {
        var wrong = new TensorAIClient("wrong").GetModelClient();
        var error = await Assert.ThrowsAsync<ClientResultException>(() => wrong.GetModelsAsync());
        Assert.Equal(401, error.Status);
        Assert.Contains("invalid_api_key", error.Message);

        Set("TENSORAI_API_KEY", null);
        Assert.Contains("TENSORAI_API_KEY", Assert.Throws<InvalidOperationException>(() => new TensorAIClient()).Message);
    }
}

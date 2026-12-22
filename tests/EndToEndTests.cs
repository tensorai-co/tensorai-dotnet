using System.Text.Json;
using Xunit;

namespace TensorAI.Tests;

/// <summary>
/// These talk to a real server, such as vLLM. The README shows how to start one:
/// TENSORAI_BASE_URL=http://localhost:8000/v1 dotnet test tests --filter EndToEnd
/// </summary>
public class EndToEndTests
{
    private sealed class RealServerFact : FactAttribute
    {
        public RealServerFact()
        {
            if (Environment.GetEnvironmentVariable("TENSORAI_BASE_URL") == null) Skip = "set TENSORAI_BASE_URL to run these";
        }
    }

    private static readonly object City = new { type = "object", properties = new { city = new { type = "string" } }, required = new[] { "city" }, additionalProperties = false };
    private readonly TensorAIClient client = new(apiKey: Environment.GetEnvironmentVariable("TENSORAI_API_KEY") ?? "none");

    private async Task<string> Model() => (await client.Models.ListAsync())[0].Id;

    [RealServerFact]
    public async Task Answers()
    {
        var response = await client.Responses.CreateAsync(new() { Model = await Model(), Input = "Say hello." });
        Assert.NotEmpty(response.OutputText);
        Assert.True(response.Usage!.OutputTokens > 0);
    }

    [RealServerFact]
    public async Task Streams()
    {
        var (text, whole) = ("", "");
        await foreach (var item in client.Responses.StreamAsync(new() { Model = await Model(), Input = "Count to five." }))
        {
            if (item.Type == "response.output_text.delta") text += item.Delta;
            whole = item.Response?.OutputText;
        }
        Assert.NotEmpty(text);
        Assert.Equal(text, whole);
    }

    [RealServerFact]
    public async Task Thinks()
    {
        // Qwen3.5's small models only think when asked to, with an option that isn't in the OpenAI spec.
        var response = await client.Responses.CreateAsync(new() { Model = await Model(), Input = "What is 17 + 25?", Extra = new() { ["chat_template_kwargs"] = new { enable_thinking = true } } });
        Assert.Equal("reasoning", response.Output[0].Type);
        Assert.NotEmpty(response.Output[0].Content[0].Text);
        Assert.NotEmpty(response.OutputText);
    }

    [RealServerFact]
    public async Task CallsFunctions()
    {
        Input input = "What's the weather in Paris? Use the tool.";
        var request = new ResponseRequest { Model = await Model(), Input = input, Tools = [Tool.Function("get_weather", "Gets the weather in a city.", City)] };
        var response = await client.Responses.CreateAsync(request);
        var call = response.FunctionCalls.First();
        Assert.Equal("get_weather", call.Name);
        Assert.True(JsonDocument.Parse(call.Arguments).RootElement.TryGetProperty("city", out _));
        response = await client.Responses.CreateAsync(request with { Input = [.. input, .. response.Output, Item.FunctionOutput(call.CallId, "Sunny, 21 degrees")] });
        Assert.NotEmpty(response.OutputText);
    }

    [RealServerFact]
    public async Task WritesJson()
    {
        var response = await client.Responses.CreateAsync(new() { Model = await Model(), Input = "What is the capital of France?", Text = TextOptions.JsonSchema("city", City) });
        Assert.NotEmpty(JsonDocument.Parse(response.OutputText).RootElement.GetProperty("city").GetString()!);
    }

    [RealServerFact]
    public async Task Chats()
    {
        var request = new ChatRequest { Model = await Model(), Messages = [new("user", "Say hello.")] };
        Assert.NotEmpty((await client.Chat.Completions.CreateAsync(request)).Choices[0].Message.Content!);
        var text = "";
        await foreach (var chunk in client.Chat.Completions.StreamAsync(request)) text += chunk.Choices.FirstOrDefault()?.Delta.Content;
        Assert.NotEmpty(text);
    }

    [RealServerFact]
    public async Task ExplainsUnknownModels() =>
        Assert.Equal(404, (await Assert.ThrowsAsync<TensorAIException>(() => client.Models.GetAsync("no-such-model"))).Status);
}

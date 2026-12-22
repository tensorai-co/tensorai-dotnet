# TensorAI .NET

The .NET library for the [TensorAI](https://tensorai.co) API: open models, paid by the token.

> **Coming soon.** The TensorAI API isn't open yet and this library isn't released, so the steps below don't work yet.

```bash
dotnet add package TensorAI
```

Set your key, which the library finds by itself:

```bash
export TENSORAI_API_KEY="your-key"
```

## Ask a question

```csharp
using OpenAI.Responses;
using TensorAI;

var client = new TensorAIClient();

ResponseResult response = await client.GetResponsesClient().CreateResponseAsync("qwen3.5-9b", "Write a haiku about the sea.");
Console.WriteLine(response.GetOutputText());
```

Requests and answers use the types from the OpenAI package, as above. It runs on .NET 8 or newer.

That package still marks Responses as experimental, so the compiler asks you to opt in. Add this to your project file:

```xml
<PropertyGroup>
  <NoWarn>$(NoWarn);OPENAI001</NoWarn>
</PropertyGroup>
```

`GetChatClient` doesn't need it.

## Stream the answer

```csharp
await foreach (var update in client.GetChatClient("qwen3.5-9b").CompleteChatStreamingAsync("Tell me a story."))
{
    foreach (var part in update.ContentUpdate) Console.Write(part.Text);
}
```

Change the defaults with options: `new TensorAIClient(options: new() { NetworkTimeout = TimeSpan.FromMinutes(5) })`.

## What works

- **Responses**, with streaming, thinking, function calling, JSON and web search
- **Chat completions**, with streaming, thinking, function calling and JSON
- **The model list**

The client only has these, so you can't call something the API doesn't support.

The [docs](https://tensorai.co/docs) cover each of these.

## Settings

| Variable | What it does |
|---|---|
| `TENSORAI_API_KEY` | Your key |
| `TENSORAI_BASE_URL` | Another address, for testing |

If you use OpenAI too, your key and settings in `OPENAI_` variables aren't used, and are never sent to TensorAI.

## About the OpenAI format

This is TensorAI's own library. It isn't a fork of OpenAI's, and OpenAI doesn't make or endorse it. The TensorAI API uses the OpenAI format, which many companies share, and this library sends its requests with the open-source [OpenAI](https://www.nuget.org/packages/OpenAI) package.

## Test

The tests talk to [tensorai-test-server](https://github.com/tensorai-co/tensorai-test-server), so they don't use a real key. Start it with `go run .` in its folder, then:

```bash
dotnet test tests
```

## License

Apache 2.0

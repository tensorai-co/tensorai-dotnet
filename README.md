# TensorAI .NET

The .NET library for the [TensorAI](https://tensorai.co) API. It also works with your own server, or an engine on your computer.

It isn't on NuGet yet, so clone it next to your project, then add it from your project's folder:

```bash
git clone https://github.com/tensorai-co/tensorai-dotnet ../tensorai-dotnet
dotnet add reference ../tensorai-dotnet/src/TensorAI.csproj
```

Get a key from your TensorAI dashboard, then set it:

```bash
export TENSORAI_API_KEY="your-key"
```

## Ask a question

```csharp
using TensorAI;

var client = new TensorAIClient();

var response = await client.Responses.CreateAsync(new() { Model = "qwen3.5-9b", Input = "Write a haiku about the sea." });
Console.WriteLine(response.OutputText);
```

## Stream the answer

```csharp
await foreach (var item in client.Responses.StreamAsync(new() { Model = "qwen3.5-9b", Input = "Tell me a story." }))
{
    if (item.Type == "response.output_text.delta") Console.Write(item.Delta);
}
```

## Use any server

The API follows the OpenAI API specification, and so do engines such as [vLLM](https://docs.vllm.ai) and [llama.cpp](https://github.com/ggml-org/llama.cpp). Give the client an address, with any domain and port:

```csharp
var client = new TensorAIClient(baseUrl: "http://localhost:8000/v1");
```

Or set `TENSORAI_BASE_URL`. A local engine needs no key. If you've set one, it's sent to that address, so only use servers you trust.

## What works

- **Responses**, with streaming, thinking, function calling, JSON and web search
- **Chat completions**, with streaming, thinking, function calling and JSON
- **The model list**

Failed requests give a `TensorAIException`, with a `Status` and a `Code`. An answer that breaks the specification is an error too, so you never get half of one. You can also change `timeout`, `maxRetries` and `headers`, and send options that only your server has with `Extra`. The [docs](https://tensorai.co/docs) cover the rest.

It needs .NET 8 or newer. It uses no other packages. It's TensorAI's own library, not a fork of OpenAI's, and it never reads your `OPENAI_` settings.

## Test

```bash
dotnet test tests
```

To test against a real model, start one with vLLM. This needs Linux and an NVIDIA GPU:

```bash
pip install vllm
vllm serve Qwen/Qwen3.5-2B --max-model-len 8192 --reasoning-parser qwen3 --enable-auto-tool-choice --tool-call-parser qwen3_xml
```

On other computers, use llama.cpp:

```bash
llama-server -hf unsloth/Qwen3.5-2B-GGUF --port 8000 --jinja --ctx-size 32768 --reasoning-budget 400
```

Then, in another terminal:

```bash
TENSORAI_BASE_URL=http://localhost:8000/v1 dotnet test tests --filter EndToEnd
```

The tests need .NET 10.

## License

MIT

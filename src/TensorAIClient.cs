using System.ClientModel;
using OpenAI;
using OpenAI.Chat;
using OpenAI.Models;
using OpenAI.Responses;

namespace TensorAI;

/// <summary>
/// Calls the TensorAI API. It has only the parts of the OpenAI format that TensorAI supports, and requests and
/// answers use the types from the OpenAI package.
/// </summary>
public sealed class TensorAIClient
{
    /// <summary>This library's version.</summary>
    public const string Version = "0.1.0";

    /// <summary>Where requests go unless you choose another address.</summary>
    public const string BaseUrl = "https://api.tensorai.co/v1";

    private readonly OpenAIClient client;

    /// <summary>Creates a client.</summary>
    /// <param name="apiKey">Your key. Leave it out to use TENSORAI_API_KEY.</param>
    /// <param name="options">Other settings. The address defaults to TENSORAI_BASE_URL, then to ours.</param>
    /// <exception cref="InvalidOperationException">There is no key.</exception>
    public TensorAIClient(string? apiKey = null, OpenAIClientOptions? options = null)
    {
        apiKey ??= Setting("TENSORAI_API_KEY")
            ?? throw new InvalidOperationException("No API key. Set TENSORAI_API_KEY, or pass a key to TensorAIClient.");
        options ??= new OpenAIClientOptions();
        options.Endpoint ??= new Uri(Setting("TENSORAI_BASE_URL") ?? BaseUrl);
        options.UserAgentApplicationId ??= $"tensorai-dotnet/{Version}";
        client = new OpenAIClient(new ApiKeyCredential(apiKey), options);
    }

    /// <summary>The Responses API.</summary>
    public ResponsesClient GetResponsesClient() => client.GetResponsesClient();

    /// <summary>The Chat Completions API, for one model.</summary>
    public ChatClient GetChatClient(string model) => client.GetChatClient(model);

    /// <summary>The list of models.</summary>
    public OpenAIModelClient GetModelClient() => client.GetOpenAIModelClient();

    private static string? Setting(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
}

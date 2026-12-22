using System.Text.Json;

namespace TensorAI;

/// <summary>What every failed request throws.</summary>
public class TensorAIException : Exception
{
    /// <summary>Such as "rate_limit_exceeded".</summary>
    public string? Code { get; }
    /// <summary>The HTTP status, or null if the server didn't answer with an error.</summary>
    public int? Status { get; }
    /// <summary>The option at fault, if there is one.</summary>
    public string? Param { get; }

    internal TensorAIException(string message, string? code, int? status = null, string? param = null, Exception? inner = null)
        : base(status == null ? message : $"{message} (status {status})", inner) => (Code, Status, Param) = (code, status, param);

    /// <summary>Reads the error that a server sent.</summary>
    internal static TensorAIException From(JsonElement error, int? status = null)
    {
        string? Text(string name) => error.ValueKind == JsonValueKind.Object && error.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : null;
        var message = Text("message") ?? (error.ValueKind == JsonValueKind.String ? error.GetString() : null);
        return new(string.IsNullOrEmpty(message) ? "The request failed." : message, Text("code"), status, Text("param"));
    }

    internal static TensorAIException From(int status, string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error)) return From(error, status);
        }
        catch (JsonException) { }
        body = body.Trim();
        return new(body == "" ? "The request failed." : body[..Math.Min(body.Length, 300)], null, status);
    }

    internal static TensorAIException Late(Exception inner) => new("The server took too long.", "timeout", inner: inner);

    internal static TensorAIException Broken(Exception inner) => new($"The connection failed: {inner.GetBaseException().Message}", "connection_failed", inner: inner);
}

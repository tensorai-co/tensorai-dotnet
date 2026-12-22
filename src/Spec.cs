using System.Text.Json;
using System.Text.RegularExpressions;

namespace TensorAI;

/// <summary>What an answer must contain, from the OpenAI API specification, and the check for it.</summary>
internal static class Spec
{
    // Each line is a shape and its fields:
    //
    //   name:kind     must be there
    //   name:kind?    must be there, but may be null
    //   name?:kind    may be missing or null
    //
    // A kind is string, number, any, or another shape. [kind] is a list. @ means the shape is named by
    // the value's own type, and types that aren't listed here are let through.
    //
    // A few details that vLLM and llama.cpp leave out may be missing here, though the specification
    // requires them. The answer is complete without them.
    private const string Shapes = """
        response id:string object:string created_at:number status?:string model:string output:[@] usage?:usage error?:failure incomplete_details?:any
        message id:string role:string status:string content:[@]
        output_text text:string annotations:[@] logprobs:[any]?
        refusal refusal:string
        reasoning id:string summary:[any] content?:[@]
        function_call call_id:string name:string arguments:string
        web_search_call id:string status:string action?:any
        url_citation url:string title:string start_index:number end_index:number
        usage input_tokens:number input_tokens_details:any output_tokens:number output_tokens_details?:any total_tokens:number
        failure code:string message:string
        event sequence_number?:number
        start id:string object:string
        response.created response:start
        response.in_progress response:start
        response.completed response:response
        response.incomplete response:response
        response.failed response:response
        response.output_item.added output_index:number item:@
        response.output_item.done output_index:number item:@
        response.output_text.delta item_id:string output_index:number content_index:number delta:string
        response.output_text.done item_id:string output_index:number content_index:number text:string
        response.reasoning_text.delta item_id:string output_index:number content_index:number delta:string
        response.function_call_arguments.delta item_id:string output_index:number delta:string
        response.function_call_arguments.done item_id:string output_index:number arguments:string
        error message:string code:string? param:string?
        completion id:string object:string created:number model:string choices:[choice] usage?:chat_usage
        choice index:number finish_reason:string message:chat_message
        chat_message role:string content:string? refusal?:string tool_calls?:[tool_call]
        tool_call id:string type:string function:function
        function name:string arguments:string
        chat_usage prompt_tokens:number completion_tokens:number total_tokens:number
        chunk id:string object:string created:number model:string choices:[chunk_choice] usage?:chat_usage
        chunk_choice index:number delta:delta finish_reason?:string
        delta content?:string refusal?:string tool_calls?:[call_part]
        call_part index:number id?:string function?:any
        models object:string data:[model]
        model id:string object:string created:number owned_by:string
        """;

    private record Field(string Name, bool Optional, string Kind, bool Nullable);

    private static readonly Dictionary<string, Field[]> Fields = Shapes.Split('\n', StringSplitOptions.TrimEntries)
        .Select(line => line.Split(' '))
        .ToDictionary(words => words[0], words => words[1..].Select(Read).ToArray());

    private static Field Read(string text)
    {
        var parts = Regex.Match(text, @"^(\w+)(\??):(.+?)(\??)$").Groups;
        return new(parts[1].Value, parts[2].Length > 0, parts[3].Value, parts[4].Length > 0);
    }

    /// <summary>Says what's wrong with a value, or null if it has the right shape.</summary>
    public static string? Check(JsonElement value, string kind, string path = "")
    {
        var here = path == "" ? "the answer" : path;
        if (kind == "any") return null;
        if (kind == "string") return value.ValueKind == JsonValueKind.String ? null : $"{here} should be text";
        if (kind == "number") return value.ValueKind == JsonValueKind.Number ? null : $"{here} should be a number";
        if (kind[0] == '[')
        {
            if (value.ValueKind != JsonValueKind.Array) return $"{here} should be a list";
            return value.EnumerateArray().Select((item, i) => Check(item, kind[1..^1], $"{path}[{i}]")).FirstOrDefault(problem => problem != null);
        }
        if (value.ValueKind != JsonValueKind.Object) return $"{here} should be an object";

        var prefix = path == "" ? "" : path + ".";
        IEnumerable<Field> fields = Fields.GetValueOrDefault(kind, []);
        if (kind is "@" or "event")
        {
            if (!value.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) return $"{prefix}type should be text";
            fields = fields.Concat(Fields.GetValueOrDefault(type.GetString()!, []));
        }
        foreach (var field in fields)
        {
            if (!value.TryGetProperty(field.Name, out var inner))
            {
                if (field.Optional) continue;
                return $"{prefix}{field.Name} is missing";
            }
            if (inner.ValueKind == JsonValueKind.Null && (field.Optional || field.Nullable)) continue;
            if (Check(inner, field.Kind, prefix + field.Name) is { } problem) return problem;
        }
        return null;
    }
}

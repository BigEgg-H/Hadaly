using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hadaly.Subsystem.AiClient.Standard;

/// <summary>
/// 工具定义（请求中使用）
/// </summary>
public class Tool
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "function";

    [JsonPropertyName("function")]
    public FunctionSchema Function { get; set; } = new();
}

/// <summary>
/// 函数Schema（工具定义内嵌）
/// </summary>
public class FunctionSchema
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("parameters")]
    public JsonElement? Parameters { get; set; } // 保留原始JSON结构
}

/// <summary>
/// 响应格式（如JSON Schema约束）
/// </summary>
public class ResponseFormat
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "text"; // "json_object", "text"

    [JsonPropertyName("json_schema")]
    public JsonSchema? JsonSchema { get; set; } // 未来扩展
}

/// <summary>
/// JSON Schema定义（预留）
/// </summary>
public class JsonSchema
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("schema")]
    public JsonElement? Schema { get; set; }

    [JsonPropertyName("strict")]
    public bool? Strict { get; set; }
}

public class StandardRequest
{
    [JsonPropertyName("model"), JsonRequired] public string Model { get; set; } = string.Empty;
    [JsonPropertyName("messages"), JsonRequired] public List<StandardMessage> Messages { get; set; } = new();
    [JsonPropertyName("max_tokens")] public int? MaxTokens { get; set; }
    [JsonPropertyName("temperature")] public double? Temperature { get; set; }
    [JsonPropertyName("top_p")] public double? TopP { get; set; }
    [JsonPropertyName("stream")] public bool Stream { get; set; }
    [JsonPropertyName("stop")] public object? Stop { get; set; } // string 或 string[]
    [JsonPropertyName("tools")] public List<Tool>? Tools { get; set; }
    [JsonPropertyName("tool_choice")] public object? ToolChoice { get; set; }
    [JsonPropertyName("response_format")] public ResponseFormat? ResponseFormat { get; set; }
    [JsonPropertyName("seed")] public long? Seed { get; set; }
    [JsonPropertyName("user")] public string? User { get; set; }
    [JsonPropertyName("extra")] public Dictionary<string, JsonElement>? Extra { get; set; }

    // 从标准JSON字符串加载（含验证）
    public static StandardRequest FromJson(string json)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var req = JsonSerializer.Deserialize<StandardRequest>(json, options) 
                  ?? throw new JsonException("反序列化失败");
        
        if (string.IsNullOrWhiteSpace(req.Model)) 
            throw new ArgumentException("model 不能为空");
        if (req.Messages == null || req.Messages.Count == 0)
            throw new ArgumentException("messages 不能为空");
        return req;
    }

    // 序列化为标准JSON
    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = false });
}

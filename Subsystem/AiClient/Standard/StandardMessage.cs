using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hadaly.Subsystem.AiClient.Standard;

/// <summary>
/// 标准消息结构（兼容完整消息与流式delta）
/// </summary>
public class StandardMessage
{
    [JsonPropertyName("role")]
    public string? Role { get; set; } // 流式chunk中可能为null

    [JsonPropertyName("content")]
    public string? Content { get; set; } // 显式允许null（tool_call场景）

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("tool_calls")]
    public List<ToolCall>? ToolCalls { get; set; }

    [JsonPropertyName("function_call")] // 旧版兼容（Claude早期/旧OpenAI）
    public FunctionCall? FunctionCall { get; set; }

    /// <summary>
    /// 验证是否为有效完整消息（用于非流式响应或流式合并后）
    /// </summary>
    public bool IsValidCompleteMessage() => 
        !string.IsNullOrWhiteSpace(Role) && 
        (Content != null || (ToolCalls != null && ToolCalls.Count > 0) || FunctionCall != null);

    /// <summary>
    /// 从JsonElement安全构建（用于ParseResponse内部）
    /// </summary>
    internal static StandardMessage? FromJsonElement(JsonElement elem)
    {
        if (elem.ValueKind == JsonValueKind.Null) return null;
        try
        {
            var msg = new StandardMessage();
            if (elem.TryGetProperty("role", out var r)) msg.Role = r.GetString();
            if (elem.TryGetProperty("content", out var c)) 
                msg.Content = c.ValueKind == JsonValueKind.Null ? null : c.GetString();
            if (elem.TryGetProperty("name", out var n)) msg.Name = n.GetString();
            
            // 优先解析新版 tool_calls
            if (elem.TryGetProperty("tool_calls", out var tc) && tc.ValueKind != JsonValueKind.Null)
                msg.ToolCalls = JsonSerializer.Deserialize<List<ToolCall>>(tc.GetRawText());
            // 兼容旧版 function_call（仅当无tool_calls时）
            else if (elem.TryGetProperty("function_call", out var fc) && fc.ValueKind != JsonValueKind.Null)
                msg.FunctionCall = JsonSerializer.Deserialize<FunctionCall>(fc.GetRawText());
            
            return msg;
        }
        catch { return null; }
    }
}

/// <summary>
/// 工具调用（新版标准）
/// </summary>
public class ToolCall
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; } = "function"; // 默认function

    [JsonPropertyName("function")]
    public Function? Function { get; set; }

    internal static ToolCall? FromJsonElement(JsonElement elem) =>
        elem.ValueKind == JsonValueKind.Null ? null :
        JsonSerializer.Deserialize<ToolCall>(elem.GetRawText());
}

/// <summary>
/// 函数定义（tool_calls内嵌）
/// </summary>
public class Function
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("arguments")]
    public string? Arguments { get; set; } // JSON字符串
}

/// <summary>
/// 旧版函数调用（兼容遗留API）
/// </summary>
public class FunctionCall
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("arguments")]
    public string? Arguments { get; set; } // JSON字符串
}

// ======================
// USAGE & ERROR
// ======================

/// <summary>
/// Token使用统计（流式最后chunk可能包含）
/// </summary>
public class Usage
{
    [JsonPropertyName("prompt_tokens")]
    public int? PromptTokens { get; set; }

    [JsonPropertyName("completion_tokens")]
    public int? CompletionTokens { get; set; }

    [JsonPropertyName("total_tokens")]
    public int? TotalTokens { get; set; }

    /// <summary>
    /// 验证是否为有效usage（至少含一个有效值）
    /// </summary>
    public bool IsValid() => 
        PromptTokens > 0 || CompletionTokens > 0 || TotalTokens > 0;
}

/// <summary>
/// 标准错误结构（用于响应中的业务错误）
/// </summary>
public class Error
{
    [JsonPropertyName("code")]
    public string? Code { get; set; } // e.g., "invalid_api_key"

    [JsonPropertyName("message")]
    public string? Message { get; set; } // 人类可读错误

    /// <summary>
    /// 转为异常消息（供日志/调试）
    /// </summary>
    public override string ToString() => 
        $"[Error] Code: {Code ?? "unknown"}, Message: {Message ?? "No details"}";
}
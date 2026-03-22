using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hadaly.Subsystem.AiClient.Standard;

public class StandardResponse
{
    [JsonPropertyName("id"), JsonRequired] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("object")] public string Object { get; set; } = "chat.completion";

    [JsonPropertyName("created"), JsonRequired]
    public long Created { get; set; }

    [JsonPropertyName("model"), JsonRequired]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("choices"), JsonRequired]
    public List<Choice> Choices { get; set; } = new();

    [JsonPropertyName("usage")] public Usage? Usage { get; set; }

    [JsonPropertyName("system_fingerprint")]
    public string? SystemFingerprint { get; set; }

    [JsonPropertyName("error")] public JSType.Error? Error { get; set; }
    [JsonPropertyName("extra")] public Dictionary<string, JsonElement>? Extra { get; set; }

    public static StandardResponse FromJson(string json)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<StandardResponse>(json, options)
               ?? throw new JsonException("无效响应JSON");
    }

    /// <summary>
    /// 智能合并标准JSON：自动识别流式chunk/非流式响应/结束chunk，统一更新逻辑
    /// - 流式中间chunk（含有效delta）→ 追加delta
    /// - 非流式响应（含message）或结束chunk（含usage/finish_reason）→ 更新全局字段+覆盖message/finish_reason
    /// - 静默容错：单次解析失败不影响整体流
    /// </summary>
    public void AppendFromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            var chunk = FromJson(json);

            // ========== 局部函数：更新全局字段 ==========
            void UpdateGlobalFields()
            {
                if (chunk.Usage != null) Usage = chunk.Usage;
                if (!string.IsNullOrEmpty(chunk.SystemFingerprint) && string.IsNullOrEmpty(SystemFingerprint))
                    SystemFingerprint = chunk.SystemFingerprint;
                if (chunk.Error != null && Error == null) Error = chunk.Error;
                if (chunk.Extra != null)
                {
                    Extra ??= new Dictionary<string, JsonElement>();
                    foreach (var (key, value) in chunk.Extra)
                        Extra[key] = value.Clone();
                }
            }

            // ========== 局部函数：安全累积Delta（参数显式可空 + 防御检查） ==========
            void AccumulateDelta(Choice target, StandardMessage? delta)
            {
                if (delta == null) return; // 消除CS8604 + 防御性兜底

                target.Delta ??= new StandardMessage();

                // Role: 仅首次设置
                if (string.IsNullOrEmpty(target.Delta.Role) && !string.IsNullOrEmpty(delta.Role))
                    target.Delta.Role = delta.Role;

                // Content: 安全追加（处理null片段）
                if (delta.Content != null)
                {
                    target.Delta.Content ??= string.Empty;
                    target.Delta.Content += delta.Content;
                }

                // ToolCalls: 按ID智能合并
                if (delta.ToolCalls?.Count > 0)
                {
                    target.Delta.ToolCalls ??= new List<ToolCall>();
                    var existingMap = target.Delta.ToolCalls
                        .Where(t => !string.IsNullOrEmpty(t.Id))
                        .ToDictionary(t => t.Id!, t => t);

                    foreach (var newTool in delta.ToolCalls)
                    {
                        if (string.IsNullOrEmpty(newTool.Id)) continue;

                        if (existingMap.TryGetValue(newTool.Id, out var existing) &&
                            !string.IsNullOrEmpty(newTool.Function?.Arguments))
                        {
                            existing.Function ??= new Function();
                            existing.Function.Arguments ??= string.Empty;
                            existing.Function.Arguments += newTool.Function.Arguments;
                        }
                        else
                        {
                            var cloned = JsonSerializer.Deserialize<ToolCall>(
                                JsonSerializer.Serialize(newTool));
                            if (cloned != null) target.Delta.ToolCalls.Add(cloned);
                        }
                    }
                }

                // FunctionCall（旧版兼容）
                if (delta.FunctionCall != null)
                {
                    target.Delta.FunctionCall ??= new FunctionCall();
                    if (!string.IsNullOrEmpty(delta.FunctionCall.Name))
                        target.Delta.FunctionCall.Name = delta.FunctionCall.Name;
                    if (!string.IsNullOrEmpty(delta.FunctionCall.Arguments))
                    {
                        target.Delta.FunctionCall.Arguments ??= string.Empty;
                        target.Delta.FunctionCall.Arguments += delta.FunctionCall.Arguments;
                    }
                }
            }

            // ========== 主逻辑 ==========
            UpdateGlobalFields();

            if (chunk.Choices.Count == 0) return;

            var currentMap = Choices.ToDictionary(c => c.Index, c => c);

            foreach (var chunkChoice in chunk.Choices)
            {
                if (chunkChoice.Index < 0) continue;

                Choice target = currentMap.TryGetValue(chunkChoice.Index, out var existing)
                    ? existing
                    : new Choice { Index = chunkChoice.Index };

                if (!currentMap.ContainsKey(chunkChoice.Index))
                {
                    Choices.Add(target);
                    currentMap[chunkChoice.Index] = target;
                    Choices = Choices.OrderBy(c => c.Index).ToList();
                }

                // 标量字段覆盖更新
                if (!string.IsNullOrEmpty(chunkChoice.FinishReason))
                    target.FinishReason = chunkChoice.FinishReason;
                if (chunkChoice.Logprobs != null)
                    target.Logprobs = chunkChoice.Logprobs;

                // ========== 智能路由核心 ==========
                bool hasValidDelta = chunkChoice.Delta != null &&
                                     (!string.IsNullOrEmpty(chunkChoice.Delta.Role) ||
                                      chunkChoice.Delta.Content != null ||
                                      (chunkChoice.Delta.ToolCalls?.Count > 0) ||
                                      chunkChoice.Delta.FunctionCall != null);

                if (hasValidDelta)
                {
                    // ✅ 关键修复：显式空断言 + 调用安全方法
                    // hasValidDelta 为 true 时 chunkChoice.Delta 必非 null
                    // 使用 ! 消除调用处警告，方法内已有防御检查
                    AccumulateDelta(target, chunkChoice.Delta!);
                }
                else if (chunkChoice.Message != null)
                {
                    // 深拷贝避免引用污染
                    target.Message = JsonSerializer.Deserialize<StandardMessage>(
                        JsonSerializer.Serialize(chunkChoice.Message));
                }
            }
        }
        catch
        {
            // 静默容错：单个chunk异常不中断流（符合SSE容错需求）
            // 实际项目建议接入日志系统
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = false });
}

// Choice 同时包含 message 与 delta（流式/非流式统一）
public class Choice
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("message")] public StandardMessage? Message { get; set; } // 非流式
    [JsonPropertyName("delta")] public StandardMessage? Delta { get; set; }     // 流式chunk
    [JsonPropertyName("logprobs")] public object? Logprobs { get; set; }
    [JsonPropertyName("finish_reason")] public string? FinishReason { get; set; }
}

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace Hadaly.Subsystem.AiClient;

public static class OpenAiHelperFunction
{
    /// <summary>
    /// 标准请求JSON → 通用AI请求JSON（兜底合成）
    /// 成功：返回合法JSON字符串（过滤null，合并extra）
    /// 失败：返回"ERROR: ..."开头的非JSON字符串
    /// </summary>
    public static string OpenAiBaseS2RShifter(string standard)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(standard))
                return "ERROR: Input standard request is null or empty";

            using var doc = JsonDocument.Parse(standard);
            var root = doc.RootElement;

            // 必要字段验证（标准规范要求）
            if (!root.TryGetProperty("model", out var modelProp) || 
                modelProp.ValueKind != JsonValueKind.String || 
                string.IsNullOrWhiteSpace(modelProp.GetString()))
                return "ERROR: Missing or invalid 'model' field in standard request";
            
            if (!root.TryGetProperty("messages", out var msgsProp) || 
                msgsProp.ValueKind != JsonValueKind.Array || 
                msgsProp.GetArrayLength() == 0)
                return "ERROR: 'messages' must be non-empty array";

            // 构建目标JSON（过滤null值 + 合并extra）
            using var stream = new MemoryStream();
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
            writer.WriteStartObject();

            // 处理标准字段（跳过extra，过滤null）
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.NameEquals("extra")) continue;
                if (prop.Value.ValueKind == JsonValueKind.Null) continue;
                
                writer.WritePropertyName(prop.Name);
                prop.Value.WriteTo(writer);
            }

            // 合并extra字段（覆盖同名标准字段，由插件负责冲突）
            if (root.TryGetProperty("extra", out var extraProp) && 
                extraProp.ValueKind == JsonValueKind.Object)
            {
                foreach (var extraField in extraProp.EnumerateObject())
                {
                    writer.WritePropertyName(extraField.Name);
                    extraField.Value.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
            writer.Flush();
            
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException jex)
        {
            return $"ERROR: JSON parse failed in S2R: {jex.Message}";
        }
        catch (Exception ex)
        {
            return $"ERROR: S2R shifter unexpected error: {ex.Message}";
        }
    }

    /// <summary>
    /// AI原始响应JSON → 标准响应JSON（兜底解析）
    /// 成功：返回严格符合标准响应Schema的JSON字符串（含默认值填充）
    /// 失败：返回"ERROR: ..."开头的非JSON字符串
    /// </summary>
    public static string OpenAiBaseR2SShifter(string aiResponse)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(aiResponse))
                return "ERROR: AI response is null or empty";

            using var doc = JsonDocument.Parse(aiResponse);
            var root = doc.RootElement;
            using var stream = new MemoryStream();
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
            writer.WriteStartObject();

            // === 必填字段：智能填充保证合法性 ===
            // id: 优先取原值，缺失则生成
            writer.WritePropertyName("id");
            if (root.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idProp.GetString()))
                writer.WriteStringValue(idProp.GetString()!);
            else
                writer.WriteStringValue(Guid.NewGuid().ToString());

            // created: 优先取原值，缺失则用当前时间
            writer.WritePropertyName("created");
            if (root.TryGetProperty("created", out var createdProp) && createdProp.TryGetInt64(out long created))
                writer.WriteNumberValue(created);
            else
                writer.WriteNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

            // model: 优先取原值，缺失则标记unknown
            writer.WritePropertyName("model");
            if (root.TryGetProperty("model", out var modelProp) && modelProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(modelProp.GetString()))
                writer.WriteStringValue(modelProp.GetString()!);
            else
                writer.WriteStringValue("unknown");

            // object: 保留原值或智能推断
            writer.WritePropertyName("object");
            if (root.TryGetProperty("object", out var objProp) && objProp.ValueKind == JsonValueKind.String)
                writer.WriteStringValue(objProp.GetString()!);
            else if (root.TryGetProperty("choices", out _) || root.TryGetProperty("delta", out _))
                writer.WriteStringValue(root.TryGetProperty("choices", out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() > 0 ? "chat.completion" : "chat.completion.chunk");
            else
                writer.WriteStringValue("chat.completion");

            // === choices: 核心兼容逻辑（流式/非流式/单content兜底）===
            writer.WritePropertyName("choices");
            writer.WriteStartArray();

            bool hasChoices = root.TryGetProperty("choices", out var choicesProp) && 
                             choicesProp.ValueKind == JsonValueKind.Array;
            bool hasTopContent = root.TryGetProperty("content", out var topContentProp) && 
                                topContentProp.ValueKind == JsonValueKind.String;

            if (hasChoices)
            {
                foreach (var choice in choicesProp.EnumerateArray())
                {
                    writer.WriteStartObject();
                    // index
                    writer.WriteNumber("index", choice.TryGetProperty("index", out var idx) && idx.TryGetInt32(out int i) ? i : 0);
                    
                    // message (非流式) / delta (流式)
                    if (choice.TryGetProperty("message", out var msg)) WriteMessage(writer, "message", msg);
                    if (choice.TryGetProperty("delta", out var delta)) WriteMessage(writer, "delta", delta);
                    
                    // finish_reason
                    if (choice.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String)
                        writer.WriteString("finish_reason", fr.GetString());
                    
                    writer.WriteEndObject();
                }
            }
            else if (hasTopContent) // 兜底：单content结构（如某些简化API）
            {
                writer.WriteStartObject();
                writer.WriteNumber("index", 0);
                writer.WritePropertyName("message");
                writer.WriteStartObject();
                writer.WriteString("role", "assistant");
                writer.WriteString("content", topContentProp.GetString());
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            else
            {
                // 无有效choices结构 → 构造空choices数组（保证JSON合法性，由上层判断内容有效性）
                // 不返回ERROR，因标准要求choices必存在，空数组仍合法
            }
            writer.WriteEndArray();

            // === 可选字段：安全提取 ===
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                writer.WritePropertyName("usage");
                usage.WriteTo(writer);
            }

            if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
            {
                writer.WritePropertyName("error");
                err.WriteTo(writer);
            }

            if (root.TryGetProperty("system_fingerprint", out var fp) && fp.ValueKind == JsonValueKind.String)
            {
                writer.WriteString("system_fingerprint", fp.GetString());
            }

            // === extra: 收集未映射字段 ===
            writer.WritePropertyName("extra");
            writer.WriteStartObject();
            var mappedProps = new[] { "id", "created", "model", "object", "choices", "usage", "error", "system_fingerprint" };
            foreach (var prop in root.EnumerateObject())
            {
                if (mappedProps.Contains(prop.Name, StringComparer.OrdinalIgnoreCase)) continue;
                writer.WritePropertyName(prop.Name);
                prop.Value.WriteTo(writer);
            }
            writer.WriteEndObject();

            writer.WriteEndObject();
            writer.Flush();
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException jex)
        {
            return $"ERROR: JSON parse failed in R2S: {jex.Message}";
        }
        catch (Exception ex)
        {
            return $"ERROR: R2S shifter unexpected error: {ex.Message}";
        }
    }

    // 辅助：安全写入message/delta结构（处理null content等边界）
    private static void WriteMessage(Utf8JsonWriter writer, string fieldName, JsonElement elem)
    {
        if (elem.ValueKind != JsonValueKind.Object) return;
        
        writer.WritePropertyName(fieldName);
        writer.WriteStartObject();
        
        if (elem.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String)
            writer.WriteString("role", r.GetString());
        
        // content: 显式处理null值（tool_call场景）
        if (elem.TryGetProperty("content", out var c))
        {
            writer.WritePropertyName("content");
            if (c.ValueKind == JsonValueKind.Null) writer.WriteNullValue();
            else if (c.ValueKind == JsonValueKind.String) writer.WriteStringValue(c.GetString());
        }
        
        // tool_calls 优先
        if (elem.TryGetProperty("tool_calls", out var tc) && tc.ValueKind != JsonValueKind.Null)
        {
            writer.WritePropertyName("tool_calls");
            tc.WriteTo(writer);
        }
        // 兼容旧版 function_call
        else if (elem.TryGetProperty("function_call", out var fc) && fc.ValueKind != JsonValueKind.Null)
        {
            writer.WritePropertyName("function_call");
            fc.WriteTo(writer);
        }
        
        writer.WriteEndObject();
    }
}

public class OpenAiClient(string modelId, Uri baseUrl) : AiClient(modelId, baseUrl,
    OpenAiHelperFunction.OpenAiBaseR2SShifter, OpenAiHelperFunction.OpenAiBaseS2RShifter)
{
    public override void Connect(string apiKey, string newModelId = "")
    {
        throw new NotImplementedException();
    }

    public override void Disconnect()
    {
        throw new NotImplementedException();
    }

    public override ConcurrentQueue<string> SendCustomMsg(string msg)
    {
        throw new NotImplementedException();
    }

    public override ThinkingAiResponse CreateResponse(ThinkingAiRequest request, StandardJsonShifterOverride? shifterOverride = null)
    {
        throw new NotImplementedException();
    }

    public override AsrAiResponse CreateResponse(AsrAiRequest request, StandardJsonShifterOverride? shifterOverride = null)
    {
        throw new NotImplementedException();
    }

    public override TtsAiResponse CreateResponse(TtsAiRequest request, StandardJsonShifterOverride? shifterOverride = null)
    {
        throw new NotImplementedException();
    }
}
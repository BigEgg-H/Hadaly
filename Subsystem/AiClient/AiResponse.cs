using System.Collections.Concurrent;
using System.Text.Json;
using Hadaly.Subsystem.AiClient.Standard;

namespace Hadaly.Subsystem.AiClient;

public enum ResponseStatus
{
    UnknownError = -1,
    Success = 0,
    Processing,
    Cancelled,
    NoInternet,
    MessageDenied,
    InvalidCall
}

public abstract class AiResponse(AiClient ownerClient)
{
    public readonly AiClient Owner = ownerClient;
    private volatile ResponseStatus _status = ResponseStatus.Processing;
    
    public ConcurrentQueue<string> SourceResponsesText { get; } = new();
    public ResponseStatus Status { get => _status; protected set => _status = value; }
    protected readonly StandardResponse Response = new(); //线程不安全，因此不对外开放，只是为了内部方便传参和读取

    protected void UpdateStatus(ResponseStatus newStatus)
    {
        Status = newStatus;
    }
    
    protected string AppendAndParseSourceResponse(string sourceResponse)
    {
        SourceResponsesText.Enqueue(sourceResponse);

        Owner.TryParseResponseToStandardFrom(sourceResponse, out string standardJson);
        
        try
        {
            using JsonDocument doc = JsonDocument.Parse(standardJson);
            Response.AppendFromJson(standardJson);
        }
        catch (JsonException e)
        {
            throw new JsonParseException($"Parse json error, json: {sourceResponse}", e);
        }
        catch (OutOfMemoryException e)
        {
            throw new MemoryOutException("AiClient", "Parse Json", e);
        }
        
        return standardJson;
    }

    public abstract void AppendResponse(string sourceResponse, ResponseStatus newStatus = ResponseStatus.Processing);
}

public class ThinkingAiResponse(AiClient ownerClient) : AiResponse(ownerClient)
{
    public ConcurrentQueue<string> AiResponseText { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> AiThinkingText { get; } = new ConcurrentQueue<string>();

    public override void AppendResponse(string sourceResponse, ResponseStatus newStatus = ResponseStatus.Processing)
    {
        string standardJson = AppendAndParseSourceResponse(sourceResponse);
        UpdateStatus(newStatus);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(standardJson);
            //TODO:解析更多需要的内容
        }
        catch (JsonException e)
        {
            throw new JsonParseException($"Lacks necessary parameters, json: {sourceResponse}", e);
        }
        catch (OutOfMemoryException e)
        {
            throw new MemoryOutException("AiClient", "Parse Json", e);
        }
    }
}

public class AsrAiResponse(AiClient ownerClient) : AiResponse(ownerClient)
{
    public override void AppendResponse(string sourceResponse, ResponseStatus newStatus = ResponseStatus.Processing)
    {
        throw new NotImplementedException();
    }
}

public class TtsAiResponse(AiClient ownerClient) : AiResponse(ownerClient)
{
    public override void AppendResponse(string sourceResponse, ResponseStatus newStatus = ResponseStatus.Processing)
    {
        throw new NotImplementedException();
    }
}


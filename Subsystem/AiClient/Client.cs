using System.Collections.Concurrent;
using System.Text.Json;

namespace Hadaly.Subsystem.AiClient;

public delegate string StandardJsonShifter(string target);

public struct StandardJsonShifterOverride(
    StandardJsonShifter parseResponseToStandard,
    StandardJsonShifter parseStandardToContext)
{
    public volatile StandardJsonShifter ParseResponseToStandard = parseResponseToStandard;
    public volatile StandardJsonShifter ParseStandardToContext = parseStandardToContext;
}

/// <summary>
/// Base AI client, provide basic function to call an AI.
/// </summary>
public abstract class AiClient
{
    /// <summary>
    /// Construction client.
    /// </summary>
    /// <param name="modelId">AI model ID</param>
    /// <param name="baseUrl">Target model's base url</param>
    /// <param name="baseResponseToStandardShifter">Default R2S shifter</param>
    /// <param name="baseStandardToContextShifter">Default S2C shifter</param>
    protected AiClient(
        string modelId,
        Uri baseUrl,
        StandardJsonShifter baseResponseToStandardShifter,
        StandardJsonShifter baseStandardToContextShifter)
    {
        _modelId = modelId;
        BaseUri = baseUrl;
        AddResponseToStandardShifterByPriority(baseResponseToStandardShifter, 0);
        AddStandardToContextShifterByPriority(baseStandardToContextShifter, 0);
    }
    
    /*Data*/
    private volatile string _modelId;
    private volatile bool _isConnected;
    private readonly SortedList<int, StandardJsonShifter> _sortedParseResponseToStandardSet = new();
    private readonly SortedList<int, StandardJsonShifter> _sortedParseStandardToContextSet = new();

    public Uri BaseUri { get; private set; }

    public bool IsConnected
    {
        get => _isConnected;
        protected set => _isConnected = value;
    }

    public string ModelId
    {
        get => _modelId;
        protected set => _modelId = value;
    }

    /*Function*/
    public abstract void Connect(string apiKey, string newModelId = "");
    public abstract void Disconnect();
    public abstract ConcurrentQueue<string> SendCustomMsg(string msg);

    public abstract ThinkingAiResponse CreateResponse(ThinkingAiRequest request,
        StandardJsonShifterOverride? shifterOverride = null);

    public abstract AsrAiResponse CreateResponse(AsrAiRequest request,
        StandardJsonShifterOverride? shifterOverride = null);

    public abstract TtsAiResponse CreateResponse(TtsAiRequest request,
        StandardJsonShifterOverride? shifterOverride = null);

    /*Other Interface*/
    public bool AddResponseToStandardShifterByPriority(StandardJsonShifter shifter, int priority)
    {
        lock (_sortedParseResponseToStandardSet)
            return _sortedParseResponseToStandardSet.TryAdd(priority, shifter);
    }
    
    public void AppendResponseToStandardShifter(StandardJsonShifter shifter)
    {
        lock (_sortedParseResponseToStandardSet)
        {
            try
            {
                _sortedParseResponseToStandardSet.Add(
                    _sortedParseResponseToStandardSet.Last().Key + 1,
                    shifter
                );
            }
            catch (InvalidOperationException)
            {
                _sortedParseResponseToStandardSet.Add(0, shifter);
            }
        }
    }

    public bool AddStandardToContextShifterByPriority(StandardJsonShifter shifter, int priority)
    {
        lock (_sortedParseStandardToContextSet)
            return _sortedParseStandardToContextSet.TryAdd(priority, shifter);
    }
    
    public void AppendStandardToContextShifter(StandardJsonShifter shifter)
    {
        lock (_sortedParseStandardToContextSet)
        {
            try
            {
                _sortedParseStandardToContextSet.Add(
                    _sortedParseStandardToContextSet.Last().Key + 1,
                    shifter
                );
            }
            catch (InvalidOperationException)
            {
                _sortedParseStandardToContextSet.Add(0, shifter);
            }
        }
    }

    /// <summary>
    /// Try parse a response JSON to a standard format JSON by the shifters which has the lower priority than 'from'.
    /// </summary>
    /// <param name="responseJson"></param>
    /// <param name="standardJson"></param>
    /// <param name="from">The highest priority to check.</param>
    /// <returns>The shifter we used in this operation.Return '-1' means operation failed.</returns>
    public int TryParseResponseToStandardFrom(string responseJson, out string standardJson, int? from = null)
    {
        if (string.IsNullOrEmpty(responseJson))
        {
            standardJson = "Response json is null or empty.";
            return -1;
        }

        string buffer = "No available shifter to parse response to standard.";
        lock (_sortedParseResponseToStandardSet)
        {
            foreach (var shifter in _sortedParseResponseToStandardSet.Reverse())
            {
                if (from != null && shifter.Key >= from)
                    continue; // skip if we need
                buffer = shifter.Value(responseJson);
                try
                {
                    JsonDocument.Parse(buffer).Dispose();//just check format, so dispose right now
                    standardJson = buffer;
                    return shifter.Key;
                }
                catch (JsonException){}
            }
        }

        standardJson = buffer;
        return -1;
    }

    /// <summary>
    /// Try parse a standard format JSON to a context JSON by the shifters which has the lower priority than 'from'.
    /// </summary>
    /// <param name="standardJson"></param>
    /// <param name="contextJson"></param>
    /// <param name="from">The highest priority to check.</param>
    /// <returns>The shifter we used in this operation.Return '-1' means operation failed.</returns>
    public int TryParseStandardToContextFrom(string standardJson, out string contextJson, int? from = null)
    {
        if (string.IsNullOrEmpty(standardJson))
        {
            contextJson = "Response json is null or empty.";
            return -1;
        }

        string buffer = "No available shifter to parse standard to context.";
        lock (_sortedParseStandardToContextSet)
        {
            foreach (var shifter in _sortedParseStandardToContextSet.Reverse())
            {
                if (from != null && shifter.Key > from)
                    continue; // skip if we need
                buffer = shifter.Value(standardJson);
                try
                {
                    JsonDocument.Parse(buffer).Dispose();//just check format, so dispose right now
                    contextJson = buffer;
                    return shifter.Key;
                }
                catch (JsonException){}
            }
        }

        contextJson = buffer;
        return -1;
    }
}

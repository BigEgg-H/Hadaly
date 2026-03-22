namespace Hadaly.Plugin;

public class PluginException : Exception
{
    public PluginException() { }

    public PluginException(string message) : base(message) { }

    public PluginException(string message, Exception inner) : base(message, inner) { }
}

public class InvalidCallException(string subsystemName, string operation, string issue)
    : PluginException($"Invalid call at {subsystemName}, operation: {operation}, issue: {issue}");

public class MemoryOutException(string subsystemName, string operation, Exception inner)
    : PluginException($"Out of memory when {operation} at {subsystemName}.", inner);
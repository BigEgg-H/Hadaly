namespace Hadaly.Android;

public class AndroidException : Exception
{
    public AndroidException() { }

    public AndroidException(string message) : base(message) { }

    public AndroidException(string message, Exception inner) : base(message, inner) { }
}

public class InvalidCallException(string subsystemName, string operation, string issue)
    : AndroidException($"Invalid call at {subsystemName}, operation: {operation}, issue: {issue}");

public class MemoryOutException(string subsystemName, string operation, Exception inner)
    : AndroidException($"Out of memory when {operation} at {subsystemName}.", inner);
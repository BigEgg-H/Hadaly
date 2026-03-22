namespace Hadaly.Subsystem;

public class SubsystemException : Exception
{
    public SubsystemException() { }

    public SubsystemException(string message) : base(message) { }

    public SubsystemException(string message, Exception inner) : base(message, inner) { }
}

public class InvalidCallException(string subsystemName, string operation, string issue)
    : SubsystemException($"Invalid call at {subsystemName}, operation: {operation}, issue: {issue}");

public class MemoryOutException(string subsystemName, string operation, Exception inner)
    : SubsystemException($"Out of memory when {operation} at {subsystemName}.", inner);
namespace Hadaly.Subsystem.AiClient;

public class ClientException : SubsystemException
{
    public ClientException() { }

    public ClientException(string message) : base(message) { }

    public ClientException(string message, Exception inner) : base(message, inner) { }
}

public class JsonParseException(string message, Exception inner) : ClientException(message, inner);
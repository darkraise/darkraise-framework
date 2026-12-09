namespace Darkraise.Remote.Testing;

/// <summary>A server's identification line could not be read: the message names the server and what arrived.</summary>
public sealed class ServerProbeException : Exception
{
    public ServerProbeException() { }

    public ServerProbeException(string message)
        : base(message) { }

    public ServerProbeException(string message, Exception innerException)
        : base(message, innerException) { }
}

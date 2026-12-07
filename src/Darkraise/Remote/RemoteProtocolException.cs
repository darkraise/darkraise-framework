using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>The far end broke the protocol, or sent something this module does not accept. It is never transient.</summary>
[Experimental("DRREMOTE001")]
public class RemoteProtocolException : RemoteException
{
    internal RemoteProtocolException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, false, endpoint, innerException) { }
}

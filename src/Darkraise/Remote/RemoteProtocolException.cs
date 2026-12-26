using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote;

/// <summary>
/// The far end broke the protocol, passed a member of <see cref="RemoteLimits"/>, or sent something this module does not
/// accept. It is never transient.
/// </summary>
[Experimental("DRREMOTE001")]
public class RemoteProtocolException : RemoteException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="endpoint">The endpoint the failure concerns, if one is known.</param>
    /// <param name="innerException">The cause, if any.</param>
    public RemoteProtocolException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, false, endpoint, innerException) { }

    // The member of RemoteLimits that was passed, null when the protocol itself was broken.
    internal string? Limit { get; init; }

    // The reason code of the DISCONNECT that ends the connection for this: 2 is a protocol error, 3 a key exchange that
    // failed, 5 a tag or MAC that does not hold.
    internal int CodeToSend { get; init; } = 2;

    // `limit` is the name of a member of RemoteLimits and `value` what that member holds, never the number the peer sent.
    internal static RemoteProtocolException Exceeds(string limit, long value, RemoteEndpoint? endpoint, int codeToSend = 2) =>
        new(string.Create(CultureInfo.InvariantCulture, $"A limit was passed: {limit} is {value}."), endpoint)
        {
            Limit = limit,
            CodeToSend = codeToSend,
        };
}

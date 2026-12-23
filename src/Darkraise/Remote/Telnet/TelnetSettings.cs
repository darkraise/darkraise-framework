using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

// What a session needs of the options. The values were checked when the options were, so nothing here checks them again. The
// endpoint is for the exception of a breach.
[Experimental("DRREMOTE001")]
internal sealed record TelnetSettings
{
    public RemoteEndpoint? Endpoint { get; init; }

    public string TerminalType { get; init; } = "xterm-256color";

    public TerminalSize Size { get; init; } = new(80, 24);

    public IReadOnlyDictionary<string, string> Environment { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    public bool OfferOptions { get; init; } = true;

    public bool RequestBinary { get; init; }

    public bool LineFeedAfterReturn { get; init; } = true;

    public int MaxSubnegotiationLength { get; init; } = 4_096;
}

using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer;

// Spec §3.5's reset: zero round trips. A session that ran a request since its last reset owes, once its lease is
// returned, the RESETCONNECTION bit on the first packet of the next rent's first request, whose answer must begin with
// the reset acknowledgement. There is no dirty tracking: with no prepared-handle cache nothing is worth keeping, so a
// used session is always reset. The idle rule's own requests at a return neither carry the bit nor count as use.
[Experimental("DRDATA001")]
internal sealed class SessionReset
{
    private bool _used;
    private bool _due;

    // The idle rule is bringing the connection to idle at its return.
    internal bool Returning { get; set; }

    // Whether the request being written carries the bit.
    internal bool Bit => _due && !Returning;

    // The request just written carried the bit, and its answer's first token must acknowledge it.
    internal bool Awaiting { get; private set; }

    internal void Written(bool carriedBit)
    {
        Awaiting = carriedBit;
        _used |= !Returning;
    }

    internal void Returned()
    {
        _due |= _used;
        _used = false;
    }

    // The answer's first token was read: the acknowledgement clears the debt; anything else leaves it, and the caller
    // breaks the connection.
    internal void Answered(bool acknowledged)
    {
        Awaiting = false;
        _due &= !acknowledged;
    }
}

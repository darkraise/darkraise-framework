using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

// One command that a session read or wrote, for the log. Option and Length are 0 for a command that has none. Length is that of
// a sub-negotiation's data, its option not counted and a doubled 255 counted once; the data themselves are kept nowhere.
[Experimental("DRREMOTE001")]
internal readonly record struct TelnetEvent(bool Sent, byte Command, byte Option, int Length);

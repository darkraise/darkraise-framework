using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Surface;

// Public types with and without the module's experimental marking. Nothing may name the marked ones with typeof:
// using them is the diagnostic the marking exists to raise.
[Experimental("DRREMOTE001")]
public sealed class Marked
{
    public sealed class Inner;
}

public sealed class Unmarked;

[Experimental("OTHER001")]
public sealed class WrongId;

internal sealed class Hidden;

using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Tests.Remote.Acceptance.Surface;

public sealed class Unmarked;

[Experimental("OTHER001")]
public sealed class WrongId;

[Experimental("DRREMOTE001")]
public sealed class Marked;

[Experimental("DRDATA001")]
public sealed class DataId;

internal sealed class InternalUnmarked;

[Experimental("DRREMOTE001")]
public sealed class Outer
{
    public sealed class PublicNested;

    public sealed class PublicNestedToo
    {
        public sealed class Deeper;
    }
}

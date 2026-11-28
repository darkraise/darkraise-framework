using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Tests.Data.Guards.Acceptance.Experimental;

public sealed class Unmarked;

[Experimental("OTHER001")]
public sealed class WrongId;

[Experimental("DRDATA001")]
public sealed class Marked;

internal sealed class InternalUnmarked;

[Experimental("DRDATA001")]
public sealed class Outer
{
    public sealed class PublicNested;

    public sealed class PublicNestedToo
    {
        public sealed class Deeper;
    }
}

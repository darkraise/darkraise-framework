using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Surface;

// Types with an experimental mark in each place that can have one, and without. Nothing may name the marked ones: using them
// is the diagnostic that the mark raises.
[Experimental("FIXTURE001")]
public sealed class Marked;

[Experimental("FIXTURE001")]
internal sealed class HiddenMarked;

public sealed class Unmarked
{
    public int Value { get; set; }
}

public sealed class WithMarkedMembers
{
    [Experimental("FIXTURE001")]
    public const int Constant = 1;

    [Experimental("FIXTURE001")]
    public WithMarkedMembers() { }

    [Experimental("FIXTURE001")]
    public event EventHandler? Changed;

    [Experimental("FIXTURE001")]
    public int Property { get; set; }

    [Experimental("FIXTURE001")]
    public void Method() => Changed?.Invoke(this, EventArgs.Empty);
}

public sealed class WithMarkedNested
{
    [Experimental("FIXTURE001")]
    public sealed class Inner;
}

internal sealed class Hidden;

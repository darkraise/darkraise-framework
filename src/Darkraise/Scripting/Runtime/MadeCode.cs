namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The code that a script made from a text, as the heap walk counts it: whatever still reaches one of its functions, its frames or
/// an error placed in it holds the text and the compiled code whole.
/// </summary>
internal sealed class MadeCode(string text, SourcePosition at) : HeapItem(Heap.ObjectBytes)
{
    // What its compiled code takes, and the blocks that hot functions of it got.
    public long Bytes { get; set; }

    // Where the script called what made it.
    public SourcePosition At { get; } = at;

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Heap.ObjectBytes + Bytes);
        tracer.VisitReference(text);
        tracer.Visit(At.Source?.Made);
    }
}

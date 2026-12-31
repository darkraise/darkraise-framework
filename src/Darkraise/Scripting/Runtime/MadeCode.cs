namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The code that a script made from a text, as the heap walk counts it: whatever still reaches one of its functions, its frames or
/// an error placed in it holds the text and the compiled code whole.
/// </summary>
internal sealed class MadeCode(string text) : HeapItem(Heap.ObjectBytes)
{
    // What its compiled code takes, and the blocks that hot functions of it got.
    public long Bytes { get; set; }

    // Where a script called what made it, or null when none did. Not that script's source, which can be made code itself: functions
    // that make each other would hold all those before them.
    public (int Line, int Column)? At { get; init; }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Heap.ObjectBytes + Bytes);
        tracer.VisitReference(text);
    }
}

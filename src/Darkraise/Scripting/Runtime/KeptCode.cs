namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The code of a script as the heap walk counts it: whatever still reaches one of its functions, its frames or an error placed in it
/// holds the text and is taken to hold the compiled code whole.
/// </summary>
internal sealed class KeptCode(string text) : HeapItem(Heap.ObjectBytes)
{
    // What its compiled code takes, and the blocks that hot functions of it got.
    public long Bytes { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Heap.ObjectBytes + Bytes);
        tracer.VisitReference(text);
    }
}

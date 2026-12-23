namespace Darkraise.Imaging.Codecs.Jbig2;

// What one page's decode may cost, and its cancellation. A few bytes can declare work without end (arithmetic data reads
// as ones past its end), so every step is charged before it is done or allocated for, in units of about a byte of
// output, against DecodeLimits.MaxDecompressedBytes. A loop that can turn without output has a cost of its own, and an
// array of arithmetic contexts costs its length. One object serves one page (its dictionaries included) on one thread.
internal sealed class Jbig2Work(DecodeLimits limits, CancellationToken cancellationToken)
{
    // The least a bitmap costs, which covers its objects: without it empty symbols would be free.
    public const int BitmapUnits = 256;

    // The least one symbol instance, halftone cell, table line, segment, reference, declared symbol or pattern, or symbol
    // received through a reference costs.
    public const int StepUnits = 64;

    // What a segment costs when a document is opened: the most its object and its places in the document's lists take.
    public const int SegmentUnits = 256;

    // What one height class and one run of export flags costs. Neither needs to give a symbol, and data that ended can go
    // on giving empty ones, so this alone ends those loops: after two million at the default limits.
    public const int ClassUnits = 1024;

    private long _left = limits.MaxDecompressedBytes;

    public DecodeLimits Limits { get; } = limits;

    // The units charged so far.
    public long Spent => Limits.MaxDecompressedBytes - _left;

    // Charges a bitmap about to be allocated and decoded, a unit a pixel, after DecodeLimits.CheckImage has passed its
    // size. The caller has refused negative sizes and sizes above int.MaxValue.
    public void ChargeBitmap(int width, int height)
    {
        Limits.CheckImage(width, height);
        Charge(BitmapUnits + ((long)width * height));
    }

    // Charges count steps of units each. count may be a number the file declares, before anything is allocated for it.
    public void ChargeSteps(long count, int units = StepUnits)
    {
        if (count > _left / units)
        {
            Refuse();
        }

        _left -= count * units;
    }

    public void Charge(long units)
    {
        if (units > _left)
        {
            Refuse();
        }

        _left -= units;
    }

    // Called once a segment, row, height class, symbol, export run, instance and grid row, before its work.
    public void Check(Jbig2Checkpoint checkpoint, long value) => Jbig2Checkpoints.Check(checkpoint, value, cancellationToken);

    private void Refuse() =>
        throw new ImageLimitExceededException($"The JBIG2 page costs more than {Limits.MaxDecompressedBytes} bytes of decoding.");
}

internal enum Jbig2Checkpoint
{
    // Value: the segment's number.
    Segment,

    // Value: the row of a generic or refinement bitmap about to be decoded.
    Row,

    // Value: how many new symbols are decoded before the height class about to be read.
    HeightClass,

    // Value: the index of the new symbol about to be decoded.
    Symbol,

    // Value: the index of the first symbol of the export run about to be read.
    ExportRun,

    // Value: the index of the symbol instance about to be placed.
    Instance,

    // Value: the row of the halftone grid about to be drawn.
    GridRow,
}

// Tests install Hook to see where each check falls and to cancel from inside one; it runs after the token is checked.
internal static class Jbig2Checkpoints
{
    [ThreadStatic]
    internal static Action<Jbig2Checkpoint, long>? Hook;

    internal static void Check(Jbig2Checkpoint checkpoint, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(checkpoint, value);
    }
}

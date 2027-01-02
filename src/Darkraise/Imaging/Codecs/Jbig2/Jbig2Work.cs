using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

// What a decode may cost, and its cancellation. A few bytes can declare work without end (arithmetic data reads as ones
// past its end), so every step is charged before it is done or allocated for, in units against
// DecodeLimits.MaxDecompressedBytes. A unit is about a pixel decoded, and what stays in memory costs at least
// UnitsPerByte a byte, so the units bound the time and the memory. A loop that can turn without output has a cost of its
// own. One object serves the opening of a file or one page (its dictionaries included) on one thread.
internal sealed class Jbig2Work
{
    // Eight pixels are a byte.
    public const int UnitsPerByte = 8;

    // The least a bitmap costs, which covers its objects and its place in a list: without it empty symbols would be free.
    public const int BitmapUnits = 80 * UnitsPerByte;

    // What a row costs beside its pixels: the pixels that fill its last byte, and the time a narrow row takes.
    public const int RowUnits = 8;

    // What a row drawn onto another bitmap costs beside the bytes it covers there, by the time it takes: on a large bitmap
    // each row lies elsewhere in memory, and a symbol may be 65,535 rows of one pixel.
    public const int DrawnRowUnits = 16;

    // The least one symbol instance, halftone cell or reference costs, which leave little or nothing behind.
    public const int StepUnits = 64;

    // What one declared symbol or pattern, line of a table, coded identifier, or symbol received through a reference
    // costs: the most its places in the lists of a segment take, which grow by doubling.
    public const int EntryUnits = 64 * UnitsPerByte;

    // What a segment costs when a file is opened, and again when it is decoded: the most its objects and its places in
    // the document's and the page's lists take.
    public const int SegmentUnits = 256 * UnitsPerByte;

    // What one height class and one run of export flags costs. Neither needs to give a symbol, and data that ended can go
    // on giving empty ones, so this alone ends those loops: after two million at the default limits.
    public const int ClassUnits = 1024;

    private readonly CancellationToken _cancellationToken;
    private readonly string _whole;
    private long _left;

    // For one page by itself.
    public Jbig2Work(DecodeLimits limits, CancellationToken cancellationToken)
        : this(limits, CallUnits(limits), cancellationToken) { }

    // For the next page of a call whose earlier ones left callLeft of CallUnits. The page has its whole budget, whatever
    // they left.
    public Jbig2Work(DecodeLimits limits, long callLeft, CancellationToken cancellationToken)
        : this(limits, callLeft, "The JBIG2 page costs", cancellationToken) { }

    private Jbig2Work(DecodeLimits limits, long callLeft, string whole, CancellationToken cancellationToken)
    {
        Limits = limits;
        CallLeft = callLeft;
        _left = limits.MaxDecompressedBytes;
        _whole = whole;
        _cancellationToken = cancellationToken;
    }

    public DecodeLimits Limits { get; }

    // What the call may still cost.
    public long CallLeft { get; private set; }

    // The units charged so far.
    public long Spent => Limits.MaxDecompressedBytes - _left;

    // What the pages of one call may cost together: the bytes of MaxDecompressedBytes, a pixel being a bit.
    public static long CallUnits(DecodeLimits limits) =>
        limits.MaxDecompressedBytes > long.MaxValue / UnitsPerByte ? long.MaxValue : limits.MaxDecompressedBytes * UnitsPerByte;

    // For reading a file's segment headers.
    public static Jbig2Work ForOpening(DecodeLimits limits, CancellationToken cancellationToken) =>
        new(limits, CallUnits(limits), "The segments of the JBIG2 file cost", cancellationToken);

    // Charges a bitmap about to be allocated and decoded, a unit a pixel, after DecodeLimits.CheckImage has passed its
    // size. The caller has refused negative sizes and sizes above int.MaxValue.
    public void ChargeBitmap(int width, int height)
    {
        Limits.CheckImage(width, height);
        Charge(BitmapCost(width, height));
    }

    public static long BitmapCost(int width, int height) => BitmapUnits + ((long)height * ((long)width + RowUnits));

    // Charges count steps of units each. count may be a number the file declares, before anything is allocated for it.
    public void ChargeSteps(long count, int units = StepUnits) =>
        Charge(count > long.MaxValue / units ? long.MaxValue : count * units);

    public void Charge(long units)
    {
        ChargeRepeated(units);
        if (units > CallLeft)
        {
            throw new LimitExceededException(
                $"The pages of the JBIG2 file cost more than {UnitsPerByte} times {Limits.MaxDecompressedBytes} bytes of "
                    + "decoding together."
            );
        }

        CallLeft -= units;
    }

    // Charges a page what was done once for all of them: it counts to the page and not to the call.
    public void ChargeRepeated(long units)
    {
        if (units > _left)
        {
            throw new LimitExceededException($"{_whole} more than {Limits.MaxDecompressedBytes} bytes of decoding.");
        }

        _left -= units;
    }

    // Called once a segment, row, height class, symbol, export run, instance and grid row, before its work.
    public void Check(Jbig2Checkpoint checkpoint, long value) => Jbig2Checkpoints.Check(checkpoint, value, _cancellationToken);
}

internal enum Jbig2Checkpoint
{
    // Value: the segment's number.
    Segment,

    // Value: the row of a generic or refinement bitmap about to be decoded, given again every 65,536 pixels of a long one,
    // or the line of a code table about to be read.
    Row,

    // Value: how many new symbols are decoded before the height class about to be read.
    HeightClass,

    // Value: the index of the new symbol or pattern about to be decoded or cut out of its collective bitmap, or of the
    // symbol whose identifier's length is about to be read.
    Symbol,

    // Value: the index of the first symbol of the export run about to be read.
    ExportRun,

    // Value: the index of the symbol instance about to be placed.
    Instance,

    // Value: the row of the halftone grid about to be drawn, given again every 65,536 cells of a long one.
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

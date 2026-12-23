namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// How a method cuts a picture into bands, and what one worker of it takes. More than MostWorkers bring nothing, or too much
// memory for what they bring.
internal sealed record DemosaicPlan(
    int Bands,
    int MostWorkers,
    long WorkerBytes,
    Func<DemosaicScratch, DemosaicWorker> CreateWorker
);

// Interpolates one band after another in its own memory. A band's rows are finished when Compute returns.
internal abstract class DemosaicWorker
{
    // False when the run stopped before the band was done.
    public abstract bool Compute(int band, BandRunner runner);

    public abstract void Deliver(int band, RawRowReceiver receiver);
}

// A worker whose band is MaxBandRows rows, border included.
internal abstract unsafe class BandWorker<TInt, TFloat>(BalancedMosaic source, int border, DemosaicScratch scratch)
    : DemosaicWorker
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    private readonly ushort* _rgb = scratch.Take<ushort>((long)RawDemosaic.MaxBandRows * source.Width * 3);

    protected BalancedMosaic Source { get; } = source;

    public static int Bands(BalancedMosaic source) => (source.Height + RawDemosaic.MaxBandRows - 1) / RawDemosaic.MaxBandRows;

    public static long BandBytes(BalancedMosaic source) =>
        DemosaicScratch.Bytes<ushort>((long)RawDemosaic.MaxBandRows * source.Width * 3);

    public sealed override bool Compute(int band, BandRunner runner)
    {
        int first = band * RawDemosaic.MaxBandRows;
        int end = Math.Min(first + RawDemosaic.MaxBandRows, Source.Height);
        if (!Interpolate(first, end, _rgb, runner))
            return false;

        for (int y = first; y < end; y++)
        {
            ushort* row = _rgb + (long)(y - first) * Source.Width * 3;
            BorderRule.Row(Source, y, border, row);
            Source.Restore<TInt, TFloat>(y, row);
        }

        return true;
    }

    public sealed override void Deliver(int band, RawRowReceiver receiver)
    {
        int first = band * RawDemosaic.MaxBandRows;
        int count = Math.Min(RawDemosaic.MaxBandRows, Source.Height - first);
        receiver(first, count, new ReadOnlySpan<ushort>(_rgb, count * Source.Width * 3));
    }

    // Writes the band's rows; what it leaves nearer than the border to an edge of the picture does not matter.
    protected abstract bool Interpolate(int first, int end, ushort* rgb, BandRunner runner);
}

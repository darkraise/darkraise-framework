using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

/// <summary>How a mosaic becomes three channels.</summary>
internal enum DemosaicMethod
{
    /// <summary>AHD for Bayer, three passes for X-Trans, bilinear for any other pattern.</summary>
    Best,

    /// <summary>PPG for Bayer, one pass for X-Trans, bilinear for any other pattern.</summary>
    Fast,

    /// <summary>Bilinear for every pattern.</summary>
    Bilinear,
}

/// <summary>What the interpolation needs beside the samples.</summary>
/// <param name="Method">The method.</param>
/// <param name="Gains">
/// The as-shot gains of red, green and blue, above 0. They steer the interpolation only: they are divided by
/// the largest, applied before it and divided out of its result, so nothing clips and the output stays in camera colour.
/// </param>
/// <param name="RgbCam"><see cref="RawCameraColor.RgbCam"/>, for the distances AHD and X-Trans measure.</param>
internal sealed record DemosaicOptions(DemosaicMethod Method, float[] Gains, float[] RgbCam);

/// <summary>Receives finished rows, top to bottom without a gap, one call at a time but not always on the same thread.</summary>
/// <param name="y">The first row.</param>
/// <param name="rowCount">The rows.</param>
/// <param name="rgb">Interleaved red, green and blue, three samples a pixel, valid only during the call.</param>
internal delegate void RawRowReceiver(int y, int rowCount, ReadOnlySpan<ushort> rgb);

/// <summary>Interpolates the two colours a mosaic lacks at every sample.</summary>
internal static class RawDemosaic
{
    /// <summary>
    /// The most rows one call of the receiver gets. It does not bound what the interpolation holds. At 6,000 columns a worker
    /// takes 3.4 MB for AHD, 2.6 MB for PPG and 2.4 MB for the bilinear method. For X-Trans it takes 14.7 MB in three passes
    /// and 8.1 MB in one whatever the width, and with it the rows of one row of tiles, 19.3 MB at 6,000 columns.
    /// </summary>
    public const int MaxBandRows = 64;

    /// <summary>
    /// Interpolates the whole picture. The working memory of every worker counts against MaxDecompressedBytes, with
    /// <paramref name="heldBytes"/>, before it is rented; the method takes fewer workers until it fits. The result does not
    /// depend on the number of workers. An exception of the receiver ends the work and reaches the caller as it is.
    /// </summary>
    /// <param name="mosaic">The samples, of one channel and with a pattern; only read.</param>
    /// <param name="options">The method and the camera's facts.</param>
    /// <param name="receiver">Gets the rows.</param>
    /// <param name="context">The limits, the workers and the token.</param>
    /// <param name="heldBytes">
    /// What the decode holds while this runs: the whole buffer behind <paramref name="mosaic"/>, which is more than its samples
    /// take when they came from a frame of floats or one with a border, and what the caller keeps beside it, such as the
    /// picture <paramref name="receiver"/> fills.
    /// </param>
    /// <exception cref="LimitExceededException">Not even one worker fits.</exception>
    public static void Run(
        RawPicture mosaic,
        DemosaicOptions options,
        RawRowReceiver receiver,
        RawDecodeContext context,
        long heldBytes
    ) => Run(mosaic, options, receiver, context, heldBytes, SimdSupport.Detected);

    /// <summary>The same on vectors of the given width, which the result does not depend on either.</summary>
    internal static void Run(
        RawPicture mosaic,
        DemosaicOptions options,
        RawRowReceiver receiver,
        RawDecodeContext context,
        long heldBytes,
        SimdWidth width
    )
    {
        if (mosaic is not { Channels: 1, Mosaic: { } pattern })
            throw new ArgumentException("The picture has no mosaic.", nameof(mosaic));

        ArgumentOutOfRangeException.ThrowIfLessThan(heldBytes, (long)mosaic.Width * mosaic.Height * sizeof(ushort));
        context.CancellationToken.ThrowIfCancellationRequested();
        var source = new BalancedMosaic(mosaic, pattern, options.Gains);
        var lab = new CameraLab(options.RgbCam);
        DemosaicPlan plan = width switch
        {
            SimdWidth.V256 => Plan<IntLane8, FloatLane8>(source, lab, options.Method),
            SimdWidth.V128 => Plan<IntLane4, FloatLane4>(source, lab, options.Method),
            _ => Plan<IntLane1, FloatLane1>(source, lab, options.Method),
        };

        var scratches = new List<DemosaicScratch>();
        try
        {
            for (int count = CountWorkers(plan, mosaic, context, heldBytes); count > 0; count--)
                scratches.Add(new DemosaicScratch((int)plan.WorkerBytes));

            var runner = new BandRunner(plan.Bands, context.CancellationToken);
            runner.Run(
                scratches.ConvertAll(plan.CreateWorker.Invoke),
                (worker, band) => worker.Compute(band, runner),
                (worker, band) => worker.Deliver(band, receiver)
            );
        }
        finally
        {
            foreach (DemosaicScratch scratch in scratches)
                scratch.Dispose();
        }
    }

    private static DemosaicPlan Plan<TInt, TFloat>(BalancedMosaic source, CameraLab lab, DemosaicMethod method)
        where TInt : unmanaged, IIntLane<TInt, TFloat>
        where TFloat : unmanaged, IFloatLane<TInt, TFloat>
    {
        if (method != DemosaicMethod.Bilinear && source.Pattern.IsBayer)
        {
            return method == DemosaicMethod.Best
                ? AhdWorker<TInt, TFloat>.Plan(source, lab)
                : PpgWorker<TInt, TFloat>.Plan(source);
        }

        if (
            method != DemosaicMethod.Bilinear
            && Math.Min(source.Width, source.Height) > XTransFrame.NoRoom
            && XTransLayout.TryCreate(source.Pattern) is { } layout
        )
        {
            int passes = method == DemosaicMethod.Best ? 3 : 1;
            return XTransWorker<TInt, TFloat>.Plan(new XTransFrame(source, layout, lab, passes));
        }

        return BilinearWorker<TInt, TFloat>.Plan(source);
    }

    private static int CountWorkers(DemosaicPlan plan, RawPicture mosaic, RawDecodeContext context, long heldBytes)
    {
        long left = context.Limits.MaxDecompressedBytes - heldBytes;
        if (plan.WorkerBytes > Math.Min(left, Array.MaxLength))
        {
            throw new LimitExceededException(
                $"Interpolating a mosaic of {mosaic.Width}x{mosaic.Height} needs {plan.WorkerBytes} bytes beside the {heldBytes} the decode holds; the MaxDecompressedBytes limit is {context.Limits.MaxDecompressedBytes}."
            );
        }

        int most = Math.Min(Math.Min(plan.MostWorkers, plan.Bands), Math.Max(context.Workers, 1));
        return (int)Math.Min(most, left / plan.WorkerBytes);
    }
}

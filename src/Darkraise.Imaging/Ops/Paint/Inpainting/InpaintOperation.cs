using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint.Inpainting;

/// <summary>What an inpainting operation fills and where it may sample from, in canvas pixels.</summary>
internal interface IInpaintRegion
{
    /// <summary>The bounds of the hole, or null when there is nothing to fill.</summary>
    RectI? HoleBounds(DocumentRevision revision);

    bool IsHole(int x, int y, byte selection);

    bool CanSample(int x, int y, byte selection);

    /// <summary>
    /// Whether the commit writes through the hole as a mask. The selection already bounds a write, so a
    /// region that IS the selection does not need one.
    /// </summary>
    bool MasksWrite { get; }
}

/// <summary>The words an operation reports itself in.</summary>
internal sealed record InpaintText(
    string Name,
    string InDevelop,
    InpaintErrorReason EmptyReason,
    string Empty,
    string TooLarge,
    string? NothingToSample,
    string Changed,
    string Gesture
);

internal sealed record InpaintJob(
    LayerId Target,
    bool SampleAllLayers,
    float Opacity,
    InpaintOptions Options,
    IInpaintRegion Region,
    InpaintText Text
);

/// <summary>
/// The pipeline content-aware fill and spot heal share (spec D59): pin, read and compute off the write
/// gate, then commit through a short command that refuses if the document moved or a gesture is live.
/// Holding the gate for the compute would freeze the window, because several gesture cancels wait for it
/// on the UI thread.
/// </summary>
internal static class InpaintOperation
{
    internal const int MaxWorkingPixels = 12_000_000;

    internal static async Task<CommandResult> RunAsync(
        Document document,
        InpaintJob job,
        IProgress<OperationProgress>? progress,
        Func<Task>? afterCompute,
        CancellationToken ct
    )
    {
        var text = job.Text;
        // Everything up to the first await runs on the caller's thread, so a caller that excludes close
        // around this call has excluded it for the pin (RevisionChain.Pin's close-race rule).
        if (document.IsDevelopComposite)
            return Refuse(InpaintErrorReason.InDevelop, text.InDevelop);
        using var pin = document.PinForComposite();
        var rev = pin.Revision;
        if (job.Region.HoleBounds(rev) is not { IsEmpty: false } bounds)
            return Refuse(text.EmptyReason, text.Empty);
        if (rev.FindLayer(job.Target) is not RasterLayer layer)
            return CommandResult.Fail(
                new CommandFailure(
                    nameof(LayerOperationError.RasterizeUnsupported),
                    $"{text.Name} requires a raster target layer."
                )
            );
        if ((layer.Locks & LayerLocks.Pixels) != 0)
            return CommandResult.Fail(
                new CommandFailure(
                    nameof(LayerLockedException),
                    $"Layer {layer.Name} is locked for Pixels"
                )
            );

        var canvas = new RectI(0, 0, rev.CanvasSize.Width, rev.CanvasSize.Height);
        int band = job.Options.SampleBandPx;
        var rect = RectI.Intersect(
            new RectI(
                bounds.X - band,
                bounds.Y - band,
                bounds.Width + 2 * band,
                bounds.Height + 2 * band
            ),
            canvas
        );
        if ((long)rect.Width * rect.Height > MaxWorkingPixels)
            return Refuse(InpaintErrorReason.SelectionTooLarge, text.TooLarge);

        int stamp = pin.Stamp;
        var sampler = document.Composite;
        InpaintRequest request;
        ushort[] pixels;
        try
        {
            (request, pixels) = await Task.Run(
                    () =>
                    {
                        var read = Read(rev, layer, job, sampler, stamp, rect);
                        return (read, Inpainter.Run(read, progress, ct));
                    },
                    ct
                )
                .ConfigureAwait(false);
        }
        catch (InpaintException ex)
        {
            return Refuse(
                ex.Reason,
                ex.Reason == InpaintErrorReason.NothingToSample && text.NothingToSample is { } own
                    ? own
                    : ex.Message
            );
        }
        ct.ThrowIfCancellationRequested();
        if (afterCompute is not null)
            await afterCompute().ConfigureAwait(false);

        // Never the caller's token: a command whose token is cancelled while it waits in the worker
        // queue is dropped without completing, and its await then holds the write gate forever.
        return await document
            .ExecuteAsync(
                new InpaintCommand(
                    job,
                    rev,
                    rect,
                    pixels,
                    job.Region.MasksWrite ? request.Hole : null,
                    () => document.IsInteractiveSessionLive
                ),
                progress: null,
                CancellationToken.None
            )
            .ConfigureAwait(false);
    }

    internal static CommandResult Refuse(InpaintErrorReason reason, string message) =>
        CommandResult.Fail(new CommandFailure(reason.ToString(), message));

    private static InpaintRequest Read(
        DocumentRevision rev,
        RasterLayer layer,
        InpaintJob job,
        CompositeSampler sampler,
        int stamp,
        RectI rect
    )
    {
        bool sampleAllLayers = job.SampleAllLayers;
        var reader = sampleAllLayers
            ? CloneSourceReader.FromComposite(sampler, stamp, rev, rect)
            : CloneSourceReader.FromLayer(layer, rect);
        bool is16 =
            (sampleAllLayers ? rev.Format : layer.Surface.Format).Depth == PixelDepth.Unorm16;
        var layerBounds = new RectI(
            layer.Offset.X,
            layer.Offset.Y,
            layer.Surface.Size.Width,
            layer.Surface.Size.Height
        );
        using var coverage = SelectionCoverage.ForRevision(rev);
        var selection = new SelectionReader(coverage, rev.CanvasSize);
        var region = job.Region;
        int n = rect.Width * rect.Height;
        var rgba = new float[n * 4];
        var hole = new byte[n];
        var available = new byte[n];
        Span<byte> px = stackalloc byte[8];
        for (int y = 0; y < rect.Height; y++)
        for (int x = 0; x < rect.Width; x++)
        {
            int cx = rect.X + x,
                cy = rect.Y + y,
                i = y * rect.Width + x;
            byte sel = selection.At(cx, cy);
            hole[i] = (byte)(region.IsHole(cx, cy, sel) ? 1 : 0);
            available[i] = (byte)(
                (sampleAllLayers || layerBounds.Contains(new PointI(cx, cy)))
                && region.CanSample(cx, cy, sel)
                    ? 1
                    : 0
            );
            reader.Read(cx, cy, px);
            float b,
                g,
                r,
                a;
            if (is16)
            {
                var p16 = MemoryMarshal.Cast<byte, ushort>(px);
                (b, g, r, a) = (p16[0] / 65535f, p16[1] / 65535f, p16[2] / 65535f, p16[3] / 65535f);
            }
            else
                (b, g, r, a) = (px[0] / 255f, px[1] / 255f, px[2] / 255f, px[3] / 255f);
            rgba[i * 4] = r * a;
            rgba[i * 4 + 1] = g * a;
            rgba[i * 4 + 2] = b * a;
            rgba[i * 4 + 3] = a;
        }
        return new InpaintRequest(rect.Width, rect.Height, rgba, hole, available, job.Options);
    }
}

internal sealed class InpaintCommand(
    InpaintJob job,
    DocumentRevision basedOn,
    RectI rect,
    ushort[] pixels,
    byte[]? writeMask,
    Func<bool> isGestureLive
) : DocumentCommand
{
    private const int T = TileFormat.TileSize;

    public override string DisplayName => job.Text.Name;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (isGestureLive())
            throw new InpaintException(InpaintErrorReason.DocumentChanged, job.Text.Gesture);
        if (!ReferenceEquals(ctx.Revision, basedOn))
            throw new InpaintException(InpaintErrorReason.DocumentChanged, job.Text.Changed);
        if (ctx.Revision.FindLayer(job.Target) is not RasterLayer layer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                $"{job.Text.Name} requires a raster target layer."
            );
        ctx.EnsureUnlocked(layer, LayerMutationKind.Pixels);
        if (
            RasterFill.Apply(
                ctx,
                layer,
                writeMask is null ? null : Mask(ctx),
                job.Opacity,
                new BufferFillSource(rect, pixels),
                dither: true,
                FillComposite.Replace
            )
            is not { } filled
        )
            return ctx.Revision;
        var root = TreeOps.Replace(
            ctx.Revision.Root,
            layer.Id,
            layer.WithSurface(filled.Surface, layer.Offset)
        );
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(filled.Region, layer));
        return ctx.With(root: root);
    }

    // Canvas-sized, as RasterFill reads it in canvas coordinates; only the tiles the rectangle touches
    // are written, the rest stay uniform zero.
    private MaskSurface Mask(CommandContext ctx)
    {
        var blank = TileSurface.CreateUniform(ctx.Revision.CanvasSize, TileFormat.Alpha8, 0);
        using var writer = ctx.OpenWriter(blank);
        for (int ty = rect.Y / T; ty <= (rect.Bottom - 1) / T; ty++)
        for (int tx = rect.X / T; tx <= (rect.Right - 1) / T; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            span.Clear();
            int y0 = Math.Max(rect.Y, ty * T),
                y1 = Math.Min(rect.Bottom, (ty + 1) * T);
            int x0 = Math.Max(rect.X, tx * T),
                x1 = Math.Min(rect.Right, (tx + 1) * T);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (writeMask![(y - rect.Y) * rect.Width + (x - rect.X)] == 1)
                    span[(y - ty * T) * T + (x - tx * T)] = 255;
        }
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        ctx.RecordDelta(delta);
        return mask;
    }
}

/// <summary>Serves precomputed straight RGBA16 pixels (R, G, B, A) over a canvas rectangle.</summary>
internal sealed class BufferFillSource(RectI rect, ushort[] rgba16) : IFillSource
{
    public void Sample16(
        double docX,
        double docY,
        out int r16,
        out int g16,
        out int b16,
        out int a16
    )
    {
        int x = (int)Math.Floor(docX) - rect.X,
            y = (int)Math.Floor(docY) - rect.Y;
        if ((uint)x >= (uint)rect.Width || (uint)y >= (uint)rect.Height)
        {
            r16 = g16 = b16 = a16 = 0;
            return;
        }
        int i = (y * rect.Width + x) * 4;
        r16 = rgba16[i];
        g16 = rgba16[i + 1];
        b16 = rgba16[i + 2];
        a16 = rgba16[i + 3];
    }
}

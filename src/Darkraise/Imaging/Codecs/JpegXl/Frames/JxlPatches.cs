// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_patch_dictionary.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// PatchDictionary: rectangles of reference frames saved before their colour transform, each drawn at one or more
// places of the frame with a blend mode per channel (PatchesStage, before the splines and the colour upsampling).
internal sealed class JxlPatches
{
    private const int NumRefPatchContext = 0;
    private const int ReferenceFrameContext = 1;
    private const int PatchSizeContext = 2;
    private const int PatchReferencePositionContext = 3;
    private const int PatchPositionContext = 4;
    private const int PatchBlendModeContext = 5;
    private const int PatchOffsetContext = 6;
    private const int PatchCountContext = 7;
    private const int PatchAlphaChannelContext = 8;
    private const int PatchClampContext = 9;
    private const int NumContexts = 10;
    private const int NumBlendModes = (int)JxlPatchBlendMode.AlphaWeightedAddBelow + 1;

    private readonly List<RefPosition> _refPositions = [];
    private readonly List<Position> _positions = [];
    private readonly List<JxlPatchBlending> _blendings = [];
    private readonly int _blendingsStride;

    private JxlPatches(int numExtraChannels) => _blendingsStride = numExtraChannels + 1;

    // Whether a patch blends an extra channel or takes an alpha (the frame then needs its extra channels upsampled
    // with the colour planes).
    public bool UsesExtraChannels { get; private set; }

    // PatchDictionary::Decode over a frame of xsize x ysize (padded) pixels.
    public static JxlPatches Read(
        JxlBitReader reader,
        long xsize,
        long ysize,
        int numExtraChannels,
        JxlReferenceFrame?[] references,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var patches = new JxlPatches(numExtraChannels);
        var decoder = JxlEntropyDecoder.Read(
            reader,
            NumContexts,
            long.MaxValue,
            bytes => budget.Charge(bytes, "patch histograms")
        );
        long numRefPatch = decoder.ReadHybridUint(NumRefPatchContext);
        // Limit max memory usage of patches to about 66 bytes per pixel.
        long numPixels = xsize * ysize;
        long maxRefPatches = 1024 + (numPixels / 4);
        long maxPatches = maxRefPatches * 4;
        long maxBlendingInfos = maxPatches * 4;
        if (numRefPatch > maxRefPatches)
        {
            throw TooMany(numRefPatch, maxRefPatches);
        }

        long totalPatches = 0;
        long nextSize = 1;
        bool chooseAlpha = numExtraChannels > 1;
        for (long id = 0; id < numRefPatch; id++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.PatchReference, id, cancellationToken);
            uint slot = decoder.ReadHybridUint(ReferenceFrameContext);
            var reference = slot < references.Length ? references[slot] : null;
            if (reference is null)
            {
                throw new MalformedFileException($"A JPEG XL patch takes an unsaved reference frame {slot}.");
            }

            if (!reference.InXyb)
            {
                throw new MalformedFileException("A JPEG XL patch takes a reference frame saved after its colour transform.");
            }

            var refPos = new RefPosition(
                (int)slot,
                decoder.ReadHybridUint(PatchReferencePositionContext),
                decoder.ReadHybridUint(PatchReferencePositionContext),
                decoder.ReadHybridUint(PatchSizeContext) + 1L,
                decoder.ReadHybridUint(PatchSizeContext) + 1L
            );
            if (refPos.X0 + refPos.XSize > reference.Width || refPos.Y0 + refPos.YSize > reference.Height)
            {
                throw new MalformedFileException("A JPEG XL patch lies outside its reference frame.");
            }

            long idCount = decoder.ReadHybridUint(PatchCountContext);
            if (idCount > maxPatches)
            {
                throw TooMany(idCount, maxPatches);
            }

            idCount++;
            totalPatches += idCount;
            if (totalPatches > maxPatches)
            {
                throw TooMany(totalPatches, maxPatches);
            }

            if (nextSize < totalPatches)
            {
                nextSize = Math.Min(nextSize * 2, maxPatches);
            }

            if (nextSize * patches._blendingsStride > maxBlendingInfos)
            {
                throw TooMany(nextSize * patches._blendingsStride, maxBlendingInfos);
            }

            budget.Charge(idCount * (16 + (12L * patches._blendingsStride)), "patch dictionary");
            // 16 more columns stand for what a row costs however narrow it is.
            budget.ChargeWork(
                long.CreateSaturating((Int128)idCount * (refPos.XSize + 16) * refPos.YSize * (3 + numExtraChannels) / 3),
                "patches"
            );
            for (long i = 0; i < idCount; i++)
            {
                if ((i & 0xFF) == 0xFF)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.PatchRead, i, cancellationToken);
                }

                long x;
                long y;
                if (i == 0)
                {
                    x = decoder.ReadHybridUint(PatchPositionContext);
                    y = decoder.ReadHybridUint(PatchPositionContext);
                }
                else
                {
                    var previous = patches._positions[^1];
                    x = previous.X + JxlMaTree.UnpackSigned(decoder.ReadHybridUint(PatchOffsetContext));
                    y = previous.Y + JxlMaTree.UnpackSigned(decoder.ReadHybridUint(PatchOffsetContext));
                    if (x < 0 || y < 0)
                    {
                        throw new MalformedFileException("A JPEG XL patch has a negative coordinate.");
                    }
                }

                if (x + refPos.XSize > xsize || y + refPos.YSize > ysize)
                {
                    throw new MalformedFileException("A JPEG XL patch lies outside its frame.");
                }

                for (int j = 0; j < patches._blendingsStride; j++)
                {
                    uint mode = decoder.ReadHybridUint(PatchBlendModeContext);
                    if (mode >= NumBlendModes)
                    {
                        throw new MalformedFileException($"A JPEG XL patch has an unknown blend mode {mode}.");
                    }

                    var blendMode = (JxlPatchBlendMode)mode;
                    bool usesAlpha = JxlPatchBlending.UsesAlpha(blendMode);
                    if (usesAlpha || (blendMode != JxlPatchBlendMode.None && j > 0))
                    {
                        patches.UsesExtraChannels = true;
                    }

                    int alpha = 0;
                    if (usesAlpha && chooseAlpha)
                    {
                        uint channel = decoder.ReadHybridUint(PatchAlphaChannelContext);
                        if (channel >= numExtraChannels)
                        {
                            throw new MalformedFileException($"A JPEG XL patch blends with a missing alpha channel {channel}.");
                        }

                        alpha = (int)channel;
                    }

                    bool clamp = JxlPatchBlending.UsesClamp(blendMode) && decoder.ReadHybridUint(PatchClampContext) != 0;
                    patches._blendings.Add(new JxlPatchBlending(blendMode, alpha, clamp));
                }

                patches._positions.Add(new Position(x, y, patches._refPositions.Count));
            }

            patches._refPositions.Add(refPos);
        }

        decoder.CheckFinalState();
        return patches;
    }

    // PatchesStage over the whole frame: each row's patches (those whose rows hold it) in dictionary order, as
    // GetPatchesForRow sorts them, blended into the colour planes (width wide) and the extra channels (each
    // extraWidths[i] wide) of rows [0, height).
    public void Apply(
        float[][] color,
        int width,
        int height,
        float[][] extra,
        int[] extraWidths,
        IReadOnlyList<JxlExtraChannelInfo> extraChannels,
        JxlReferenceFrame?[] references,
        CancellationToken cancellationToken
    )
    {
        int count = _positions.Count;
        int[] byStart = [.. Enumerable.Range(0, count).OrderBy(i => _positions[i].Y)];
        int[] byEnd = [.. Enumerable.Range(0, count).OrderBy(i => End(i))];
        var active = new SortedSet<int>();
        int colors = color.Length;
        int channels = colors + extra.Length;
        var bg = new JxlRow[channels];
        var fg = new JxlRow[channels];
        float[] scratch = new float[(long)channels * width];
        int nextStart = 0;
        int nextEnd = 0;
        for (int y = 0; y < height && (active.Count > 0 || nextStart < count); y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.PatchRow, y, cancellationToken);
            while (nextEnd < count && End(byEnd[nextEnd]) <= y)
            {
                active.Remove(byEnd[nextEnd++]);
            }

            while (nextStart < count && _positions[byStart[nextStart]].Y <= y)
            {
                active.Add(byStart[nextStart++]);
            }

            for (int c = 0; c < colors; c++)
            {
                bg[c] = new JxlRow(color[c], y * width);
            }

            for (int i = 0; i < extra.Length; i++)
            {
                bg[colors + i] = new JxlRow(extra[i], y * extraWidths[i]);
            }

            int drawn = 0;
            foreach (int index in active)
            {
                JxlCheckpoints.Check(JxlCheckpoint.PatchDraw, ++drawn, cancellationToken);
                var pos = _positions[index];
                var refPos = _refPositions[pos.RefIndex];
                if (pos.X >= width)
                {
                    continue;
                }

                var reference = references[refPos.Slot]!;
                int bx = (int)pos.X;
                int refRow = (int)(refPos.Y0 + y - pos.Y) * reference.Width;
                int offset = refRow + (int)refPos.X0 - bx;
                for (int c = 0; c < colors; c++)
                {
                    fg[c] = new JxlRow(reference.Color[Math.Min(c, reference.Color.Length - 1)], offset);
                }

                for (int i = 0; i < extra.Length; i++)
                {
                    fg[colors + i] = new JxlRow(reference.Extra[i], offset);
                }

                int x1 = (int)Math.Min(pos.X + refPos.XSize, width);
                JxlBlending.Perform(
                    bg,
                    fg,
                    bg,
                    colors,
                    bx,
                    x1 - bx,
                    _blendings[index * _blendingsStride],
                    System
                        .Runtime.InteropServices.CollectionsMarshal.AsSpan(_blendings)
                        .Slice((index * _blendingsStride) + 1, extra.Length),
                    extraChannels,
                    scratch
                );
            }
        }

        long End(int index) => _positions[index].Y + _refPositions[_positions[index].RefIndex].YSize;
    }

    private static LimitExceededException TooMany(long count, long limit) =>
        new($"A JPEG XL patch dictionary holds {count} entries where the frame admits {limit}.");

    // PatchReferencePosition: a rectangle of a reference slot.
    private readonly record struct RefPosition(int Slot, long X0, long Y0, long XSize, long YSize);

    // PatchPosition: where one copy of a reference rectangle goes.
    private readonly record struct Position(long X, long Y, int RefIndex);
}

// A frame saved into a reference slot: its colour planes (one for a gray modular frame) and extra channels, Width x
// Height each, and whether they precede the colour transform (ib_is_in_xyb).
internal sealed record JxlReferenceFrame(int Width, int Height, float[][] Color, float[][] Extra, bool InXyb);

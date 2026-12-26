// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/tcd.c, src/lib/openjp2/t1.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Decodes one tile at a time to samples: packets, blocks, wavelet, component transform and level shift. Ported from
// opj_tcd_decode_tile and opj_t1_clbl_decode_processor. One decode owns an instance, which keeps its planes from one tile
// to the next.
internal sealed class TileDecoder
{
    // The most samples of a code-block.
    private const int MaxBlockSamples = 4096;

    // What opj_t1_decode_cblk takes, a region of interest's shift included.
    private const int MaxBitPlanes = 30;

    // Wavelet's largest plane.
    private const int MaxPlaneSamples = int.MaxValue / 4;

    // Samples of a plane, or bytes of a tile, taken between two checks for cancellation.
    private const int MaxStep = 1 << 20;

    private readonly IByteSource _source;
    private readonly CodestreamIndex _index;
    private readonly int _reduction;
    private readonly RectI _area;
    private readonly Jpeg2000Budget _budget;
    private readonly List<DecodeWarning> _warnings;
    private readonly CancellationToken _cancellationToken;

    private readonly bool[] _requested;
    private readonly BlockBuffers _buffers;
    private readonly int[] _coefficients = new int[MaxBlockSamples];
    private readonly BlockDecoder _blockDecoder = new();
    private HighThroughputBlockDecoder? _highThroughputDecoder;

    // By component, of the tile decoded last.
    private readonly int[]?[] _planes;
    private readonly RectI[] _areas;

    // area: the part of the reference grid whose samples have to be right. components: those to decode.
    internal TileDecoder(
        IByteSource source,
        CodestreamIndex index,
        int reduction,
        RectI area,
        IReadOnlyList<int> components,
        Jpeg2000Budget budget,
        List<DecodeWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        _source = source;
        _index = index;
        _reduction = reduction;
        _area = area;
        _budget = budget;
        _warnings = warnings;
        _cancellationToken = cancellationToken;
        _buffers = new BlockBuffers(budget);
        int count = index.Header.Components.Count;
        _planes = new int[]?[count];
        _areas = new RectI[count];
        _requested = new bool[count];
        foreach (int component in components)
            _requested[component] = true;
    }

    // tile: one with a sample of a requested component in the area. False when the file has no part of it.
    internal bool TryDecode(int tile)
    {
        Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Tile, tile, _cancellationToken);
        TileIndexEntry entry = _index.Tiles[tile];
        if (entry.Parts.Count == 0)
            return false;

        TileLayout layout = TileLayout.Create(_index.Header, entry.Coding, tile, encoding: false, _budget, _cancellationToken);
        bool transformed = IsTransformed(entry.Coding, layout);
        var selection = new TileSelection(_index.Header, layout, _reduction, _area, _requested, transformed);
        DecodeBlocks(entry, layout, selection);
        for (int c = 0; c < _planes.Length; c++)
            if (selection.Resolutions(c) > 1)
                InvertWavelet(c, layout.Components[c], selection.Resolutions(c));
        _budget.Release(layout.ChargedBytes);

        if (transformed && selection.Resolutions(0) > 0)
            foreach (Range band in Bands(_areas[0], _cancellationToken))
            {
                Span<int> first = Plane(0)[band];
                Span<int> second = Plane(1)[band];
                Span<int> third = Plane(2)[band];
                if (entry.Coding.Components[0].Reversible)
                    ComponentTransform.InverseReversible(first, second, third);
                else
                    ComponentTransform.InverseIrreversible(Floats(first), Floats(second), Floats(third));
            }
        for (int c = 0; c < _planes.Length; c++)
        {
            if (selection.Resolutions(c) == 0)
                continue;
            CodestreamComponent component = _index.Header.Components[c];
            foreach (Range band in Bands(_areas[c], _cancellationToken))
            {
                Span<int> samples = Plane(c)[band];
                if (entry.Coding.Components[c].Reversible)
                    ComponentTransform.ShiftToSamples(samples, component);
                else
                    ComponentTransform.RoundToSamples(Floats(samples), samples, component);
            }
        }
        return true;
    }

    // The samples TryDecode found of a requested component, row by row over area, its whole part of the tile at the
    // reduction. The array may be longer, and the next tile may be decoded into it.
    internal int[] Samples(int component, out RectI area)
    {
        area = _areas[component];
        return _planes[component] ?? [];
    }

    // A plane of zero samples, charged to the budget.
    internal static int[] Allocate(long samples, Jpeg2000Budget budget)
    {
        budget.Charge(samples * sizeof(int));
        if (samples > MaxPlaneSamples)
            throw new ImageLimitExceededException($"The JPEG 2000 image needs {samples} samples of a component at once.");
        return new int[(int)samples];
    }

    // The samples of a plane over area in pieces of whole rows, with a check for cancellation before each.
    internal static IEnumerable<Range> Bands(RectI area, CancellationToken cancellationToken)
    {
        int rows = Math.Max(MaxStep / Math.Max(area.Width, 1), 1);
        for (int y = 0; y < area.Height; y += rows)
        {
            Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Rows, y, cancellationToken);
            yield return (y * area.Width)..(Math.Min(y + rows, area.Height) * area.Width);
        }
    }

    // OpenJPEG gives a tile up whose first three components differ; here they are left as they were coded.
    private bool IsTransformed(TileCoding coding, TileLayout layout)
    {
        if (!coding.MultiComponentTransform || !_requested.AsSpan(0, Math.Min(3, _requested.Length)).Contains(true))
            return false;
        bool fits = layout.Components.Count >= 3;
        for (int c = 1; c < 3 && fits; c++)
        {
            RectI first = Reduced(layout.Components[0]);
            RectI other = Reduced(layout.Components[c]);
            fits =
                (first.Width, first.Height) == (other.Width, other.Height)
                && coding.Components[0].Reversible == coding.Components[c].Reversible;
        }
        if (!fits)
            Jp2Boxes.Warn(
                _warnings,
                Jpeg2000Warnings.Damaged,
                "The JPEG 2000 codestream transforms components together that do not match; the transform is left out."
            );
        return fits;
    }

    private RectI Reduced(TileComponentLayout component) => component.Resolutions[component.Coding.Levels - _reduction].Area;

    private void DecodeBlocks(TileIndexEntry entry, TileLayout layout, TileSelection selection)
    {
        byte[] data = ReadPackets(entry.Parts, out int length);
        var packets = new PacketReader(_index.Header, entry, layout, selection, data, length, _budget, _cancellationToken);
        WarnOf(packets.Read());

        long decoded = 0;
        for (int c = 0; c < _planes.Length; c++)
        {
            int resolutions = selection.Resolutions(c);
            if (resolutions == 0)
                continue;
            TileComponentLayout component = layout.Components[c];
            RectI area = Reduced(component);
            TakePlane(c, area);
            for (int r = 0; r < resolutions; r++)
            for (int b = 0; b < component.Resolutions[r].Bands.Count; b++)
            {
                BandLayout band = component.Resolutions[r].Bands[b];
                foreach (PrecinctLayout precinct in band.Precincts)
                {
                    if (!selection.Includes(c, r, b, precinct.Area))
                        continue;
                    for (int i = 0; i < precinct.BlocksWide * precinct.BlocksHigh; i++)
                    {
                        RectI block = band.BlockArea(precinct, i);
                        if (!selection.Includes(c, r, b, block))
                            continue;
                        Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Block, decoded++, _cancellationToken);
                        DecodeBlock(packets, precinct.FirstBlock + i, block, component.Coding, band, Plane(c), area.Width);
                    }
                }
            }
        }
        packets.Release();
        _budget.Release(data.Length);
    }

    private void WarnOf(PacketEnd end)
    {
        // The reader of the headers has told of a codestream that ends too early.
        if (end == PacketEnd.Complete || end != PacketEnd.Damaged && _index.Truncated)
            return;
        if (end == PacketEnd.Missing)
            Jp2Boxes.Warn(
                _warnings,
                Jpeg2000Warnings.Truncated,
                "A tile of the JPEG 2000 codestream ends before its last packet; the picture lacks what is missing."
            );
        else
            Jp2Boxes.Warn(
                _warnings,
                Jpeg2000Warnings.Damaged,
                "The JPEG 2000 codestream holds a damaged packet; the rest of its tile is left out."
            );
    }

    private byte[] ReadPackets(List<TilePart> parts, out int length)
    {
        long bytes = PacketReader.BlockDataMargin;
        foreach (TilePart part in parts)
            bytes += part.Length;
        _budget.Charge(bytes);
        if (bytes > Array.MaxLength)
            throw new ImageLimitExceededException($"A tile of the JPEG 2000 codestream takes {bytes} bytes.");
        byte[] data = GC.AllocateUninitializedArray<byte>((int)bytes);
        length = 0;
        foreach (TilePart part in parts)
        {
            Span<byte> rest = data.AsSpan(length, (int)part.Length);
            for (int read = 1; read > 0 && rest.Length > 0; rest = rest[read..])
            {
                _cancellationToken.ThrowIfCancellationRequested();
                read = _source.ReadAt(part.Offset + part.Length - rest.Length, rest[..Math.Min(rest.Length, MaxStep)]);
                length += read;
            }
        }
        return data;
    }

    private void TakePlane(int component, RectI area)
    {
        long samples = (long)area.Width * area.Height;
        int[] plane = _planes[component] ?? [];
        if (plane.Length >= samples)
        {
            foreach (Range band in Bands(area, _cancellationToken))
                plane.AsSpan()[band].Clear();
        }
        else
        {
            _planes[component] = null;
            _budget.Release((long)plane.Length * sizeof(int));
            plane = Allocate(samples, _budget);
        }
        _planes[component] = plane;
        _areas[component] = area;
    }

    private void DecodeBlock(
        PacketReader packets,
        int index,
        RectI area,
        ComponentCoding coding,
        BandLayout band,
        Span<int> plane,
        int stride
    )
    {
        if (!packets.TryGetBlock(index, out int bitPlanes))
            return;
        Span<int> coefficients = _coefficients.AsSpan(0, area.Width * area.Height);
        Span<byte> data = packets.BlockData(index, _buffers, out ReadOnlySpan<BlockSegment> segments);
        bool decoded;
        // Bit-planes over what the block decoders take. A region of interest stands above the background, whose lowest
        // planes are then left out (ITU-T T.800 H.3.4).
        int excess;
        if ((coding.Style & BlockStyle.HighThroughput) != 0)
        {
            excess = Math.Max(band.BitPlanes + coding.RoiShift - MaxBitPlanes, 0);
            decoded =
                excess == 0
                && (_highThroughputDecoder ??= new HighThroughputBlockDecoder()).TryDecode(
                    data,
                    segments,
                    bitPlanes,
                    coding.RoiShift,
                    band.BitPlanes,
                    coding.Style,
                    area.Width,
                    area.Height,
                    coefficients
                );
        }
        else
        {
            excess = Math.Max(bitPlanes + coding.RoiShift - MaxBitPlanes, 0);
            decoded = excess == 0 || bitPlanes is > 0 and <= MaxBitPlanes;
            if (decoded)
                _blockDecoder.Decode(
                    data,
                    segments,
                    bitPlanes - excess,
                    coding.RoiShift,
                    band.Orientation,
                    coding.Style,
                    area.Width,
                    area.Height,
                    coefficients
                );
        }
        if (excess > 0)
            Jp2Boxes.Warn(
                _warnings,
                Jpeg2000Warnings.PrecisionReduced,
                $"The JPEG 2000 codestream holds code-blocks of over {MaxBitPlanes} bit-planes; their lowest planes, or the blocks, are left out."
            );
        else if (!decoded)
            Jp2Boxes.Warn(
                _warnings,
                Jpeg2000Warnings.Damaged,
                "The JPEG 2000 codestream holds a damaged code-block, which is left out."
            );
        if (!decoded)
            return;

        if (coding.RoiShift != 0)
            ShiftRegionDown(coefficients, coding.RoiShift - excess, excess);
        int left = band.PlaneX + area.X - band.Area.X;
        int top = band.PlaneY + area.Y - band.Area.Y;
        float step = 0.5f * band.StepSize;
        for (int y = 0; y < area.Height; y++)
        {
            ReadOnlySpan<int> row = coefficients.Slice(y * area.Width, area.Width);
            Span<int> target = plane.Slice((top + y) * stride + left, area.Width);
            if (coding.Reversible)
                Halve(row, target);
            else
                Scale(row, step, Floats(target));
        }
    }

    // Values in half units to whole ones, towards zero.
    private static void Halve(ReadOnlySpan<int> values, Span<int> halves)
    {
        for (int i = 0; i < halves.Length && i < values.Length; i++)
            halves[i] = values[i] / 2;
    }

    private static void Scale(ReadOnlySpan<int> values, float step, Span<float> scaled)
    {
        for (int i = 0; i < scaled.Length && i < values.Length; i++)
            scaled[i] = values[i] * step;
    }

    // The coefficients of a region of interest stand shift bit-planes above all others (ITU-T T.800 H.1). Values are in
    // half units, of which the lowest excess planes were left out. OpenJPEG holds values in half units against a threshold in
    // whole ones, and so takes the background's highest plane for the region's; and it clears blocks at a shift over 30.
    private static void ShiftRegionDown(Span<int> coefficients, int shift, int excess)
    {
        // Such a block has no plane above the shift.
        if (shift >= MaxBitPlanes)
            return;
        for (int i = 0; i < coefficients.Length; i++)
        {
            int value = coefficients[i];
            long magnitude = Math.Abs((long)value);
            if (magnitude >= 2L << shift)
                magnitude >>= shift;
            else
                magnitude = Math.Min(magnitude << Math.Min(excess, MaxBitPlanes + 1), int.MaxValue);
            coefficients[i] = (int)(value < 0 ? -magnitude : magnitude);
        }
    }

    private void InvertWavelet(int component, TileComponentLayout layout, int resolutions)
    {
        if (_reduction > 0)
            layout = layout with { Resolutions = [.. layout.Resolutions.Take(resolutions)] };
        long scratch = (long)Wavelet.ScratchLength(layout.Plane) * sizeof(int);
        _budget.Charge(scratch);
        if (layout.Coding.Reversible)
            Wavelet.Inverse53(Plane(component), layout, resolutions - 1, _cancellationToken);
        else
            Wavelet.Inverse97(Floats(Plane(component)), layout, resolutions - 1, _cancellationToken);
        _budget.Release(scratch);
    }

    private Span<int> Plane(int component) => _planes[component].AsSpan(0, _areas[component].Width * _areas[component].Height);

    private static Span<float> Floats(Span<int> plane) => MemoryMarshal.Cast<int, float>(plane);
}

// The part of a tile a decode needs: how many resolutions of each component, and in each band the coefficients the samples
// of an area are made of. Ported from opj_tcd_is_subband_area_of_interest.
internal sealed class TileSelection
{
    // How many coefficients of a band beside the area's own reach into it, over any number of levels: a level reaches 1
    // or 2 further and halves what the level above asked for. OpenJPEG takes 3 for the 9/7 filter and doubts it.
    private const int ReversibleMargin = 2;
    private const int IrreversibleMargin = 4;

    private readonly ComponentSelection[] _components;

    // area: on the reference grid. transformed: whether the first three components are transformed together, so that each
    // needs the others.
    internal TileSelection(
        CodestreamHeader header,
        TileLayout layout,
        int reduction,
        RectI area,
        ReadOnlySpan<bool> requested,
        bool transformed
    )
    {
        _components = new ComponentSelection[layout.Components.Count];
        bool aligned = transformed && Grid(header, 0) == Grid(header, 1) && Grid(header, 0) == Grid(header, 2);
        for (int c = 0; c < _components.Length; c++)
        {
            bool joined = transformed && c < 3;
            if (!requested[c] && !joined)
                continue;
            TileComponentLayout component = layout.Components[c];
            RectI window =
                joined && !aligned
                    ? component.Plane
                    : RectI.Intersect(TileLayout.ComponentArea(area, header.Components[c]), component.Plane);
            if (window.IsEmpty)
                continue;
            int resolutions = component.Coding.Levels - reduction + 1;
            _components[c] = new ComponentSelection(
                resolutions,
                window == component.Plane ? null : Bands(window, component, resolutions)
            );
        }
    }

    // 0 for a component that is not needed.
    internal int Resolutions(int component) => _components[component].Resolutions;

    // Whether any coefficient of area, in the coordinates of a band of the resolution, is needed.
    internal bool Includes(int component, int resolution, int band, RectI area)
    {
        ref readonly ComponentSelection selection = ref _components[component];
        if (resolution >= selection.Resolutions || selection.Bands is not { } bands)
            return resolution < selection.Resolutions;
        RectI needed = bands[resolution * 3 + band];
        return area.X < needed.Right && area.Right > needed.X && area.Y < needed.Bottom && area.Bottom > needed.Y;
    }

    private static (int, int) Grid(CodestreamHeader header, int component) =>
        (header.Components[component].Dx, header.Components[component].Dy);

    private static RectI[] Bands(RectI window, TileComponentLayout component, int resolutions)
    {
        int margin = component.Coding.Reversible ? ReversibleMargin : IrreversibleMargin;
        var bands = new RectI[resolutions * 3];
        for (int r = 0; r < resolutions; r++)
        for (int b = 0; b < component.Resolutions[r].Bands.Count; b++)
        {
            BandLayout band = component.Resolutions[r].Bands[b];
            RectI needed = TileLayout.BandArea(window, band.Orientation, component.Coding.Levels - r);
            int left = Math.Max(needed.X - margin, band.Area.X);
            int top = Math.Max(needed.Y - margin, band.Area.Y);
            int right = (int)Math.Min((long)needed.Right + margin, band.Area.Right);
            int bottom = (int)Math.Min((long)needed.Bottom + margin, band.Area.Bottom);
            bands[r * 3 + b] = new RectI(left, top, right - left, bottom - top);
        }
        return bands;
    }

    // Resolutions: how many, from the coarsest, 0 for none. Bands: the coefficients needed, three entries a resolution, or
    // null for all of them.
    private readonly record struct ComponentSelection(int Resolutions, RectI[]? Bands);
}

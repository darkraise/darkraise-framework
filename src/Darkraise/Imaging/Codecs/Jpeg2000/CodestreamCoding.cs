// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Gathers the coding segments of the main header, or of one tile's tile-part headers, and settles which holds for each
// component. opj_j2k_read_* write into one set of parameters, so there a COD wipes out the COC before it; ITU-T T.800
// A.6 ranks them whatever their order is: a tile's COC, its COD, the main COC, the main COD, and quantization alike.
// Of two segments of the same kind the later holds.
internal sealed class CodestreamCoding(int componentCount)
{
    // What a tile with a coding of its own takes besides its segments: this object with the table of its components, the
    // TileCoding made of it and the tile's place in the index.
    internal const int TileBytes = 512;

    // What a segment's contents take beside 8 bytes for each of its own: a wavelet's step or a precinct has one byte or
    // more, a progression change seven.
    private const int SegmentBytes = 80;

    // A ComponentCoding and the head of its array of steps.
    private const int ComponentCodingBytes = 96;

    // Null until a segment needs them, as few tiles have either.
    private Dictionary<int, ComponentSegments>? _components;
    private List<ProgressionChange>? _changes;
    private CodestreamDefaults? _defaults;
    private CodestreamQuantization? _quantization;

    internal bool HasDefaults => _defaults is not null;

    internal bool HasQuantization => _quantization is not null;

    // Whether marker is one of the segments Read takes.
    internal static bool Takes(int marker) =>
        marker
            is CodestreamMarkers.CodingDefault
                or CodestreamMarkers.CodingComponent
                or CodestreamMarkers.QuantizationDefault
                or CodestreamMarkers.QuantizationComponent
                or CodestreamMarkers.RegionOfInterest
                or CodestreamMarkers.ProgressionChange;

    // What Read keeps of a segment of length bytes.
    internal static long KeptBytes(int length) => SegmentBytes + 8L * length;

    // data: the segment after its length.
    internal void Read(int marker, ReadOnlySpan<byte> data)
    {
        switch (marker)
        {
            case CodestreamMarkers.CodingDefault:
                _defaults = CodestreamSegments.ReadDefaults(data);
                break;
            case CodestreamMarkers.CodingComponent:
                int component = CodestreamSegments.ReadComponent(ref data, componentCount);
                SegmentsOf(component).Blocks = CodestreamSegments.ReadComponentBlocks(data);
                break;
            case CodestreamMarkers.QuantizationDefault:
                _quantization = CodestreamSegments.ReadQuantization(data, "QCD");
                break;
            case CodestreamMarkers.QuantizationComponent:
                component = CodestreamSegments.ReadComponent(ref data, componentCount);
                SegmentsOf(component).Quantization = CodestreamSegments.ReadQuantization(data, "QCC");
                break;
            case CodestreamMarkers.RegionOfInterest:
                component = CodestreamSegments.ReadComponent(ref data, componentCount);
                SegmentsOf(component).RegionShift = CodestreamSegments.ReadRegionShift(data);
                break;
            case CodestreamMarkers.ProgressionChange:
                (_changes ??= []).AddRange(CodestreamSegments.ReadProgressionChanges(data, componentCount));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(marker));
        }
    }

    // main: the main header's segments, for a tile, or null for the main header, which must have its defaults.
    // charge: told the bytes of what is made before it is made, but for the main header's own array and its first coding,
    // which every file has; components that are coded alike share.
    internal TileCoding Resolve(CodestreamCoding? main, Action<long> charge)
    {
        CodestreamDefaults defaults = _defaults ?? main!._defaults!;
        var made = new Dictionary<(CodestreamBlockCoding, CodestreamQuantization, int), ComponentCoding>();
        if (main is not null)
            charge((long)componentCount * IntPtr.Size);
        var components = new ComponentCoding[componentCount];
        for (int i = 0; i < components.Length; i++)
        {
            ComponentSegments own = _components?.GetValueOrDefault(i) ?? default;
            ComponentSegments general = main?._components?.GetValueOrDefault(i) ?? default;
            CodestreamBlockCoding blocks = own.Blocks ?? _defaults?.Blocks ?? general.Blocks ?? main!._defaults!.Blocks;
            CodestreamQuantization quantization =
                own.Quantization ?? _quantization ?? general.Quantization ?? main!._quantization!;
            int shift = own.RegionShift ?? general.RegionShift ?? 0;
            if (!made.TryGetValue((blocks, quantization, shift), out ComponentCoding? coding))
            {
                if (main is not null || made.Count > 0)
                    charge(ComponentCodingBytes + (HoldsSteps(blocks, quantization) ? 0 : 8L * StepCount(blocks)));
                coding = Combine(blocks, quantization, shift);
                made.Add((blocks, quantization, shift), coding);
            }
            components[i] = coding;
        }
        return new TileCoding
        {
            Progression = defaults.Progression,
            Layers = defaults.Layers,
            MultiComponentTransform = defaults.MultiComponentTransform,
            StartMarkers = defaults.StartMarkers,
            EndMarkers = defaults.EndMarkers,
            // A tile's progression changes replace the main header's (T.800 A.6.6); OpenJPEG appends them.
            Changes = _changes ?? main?._changes ?? [],
            Components = components,
        };
    }

    private ref ComponentSegments SegmentsOf(int component) =>
        ref CollectionsMarshal.GetValueRefOrAddDefault(_components ??= [], component, out _);

    private static int StepCount(CodestreamBlockCoding blocks) => 3 * blocks.Levels + 1;

    // Whether the segment's steps are the component's as they stand.
    private static bool HoldsSteps(CodestreamBlockCoding blocks, CodestreamQuantization quantization) =>
        quantization.Style != QuantizationStyle.ScalarDerived && quantization.Steps.Count == StepCount(blocks);

    private static ComponentCoding Combine(CodestreamBlockCoding blocks, CodestreamQuantization quantization, int shift) =>
        new()
        {
            Levels = blocks.Levels,
            BlockWidthLog2 = blocks.WidthLog2,
            BlockHeightLog2 = blocks.HeightLog2,
            Style = blocks.Style,
            Reversible = blocks.Reversible,
            Precincts = blocks.Precincts,
            WritesPrecincts = blocks.WritesPrecincts,
            Quantization = quantization.Style,
            GuardBits = quantization.GuardBits,
            Steps = HoldsSteps(blocks, quantization) ? quantization.Steps : Steps(quantization, StepCount(blocks)),
            RoiShift = shift,
        };

    private static QuantizationStep[] Steps(CodestreamQuantization quantization, int count)
    {
        // OpenJPEG keeps its zeros for bands the segment does not reach.
        var steps = new QuantizationStep[count];
        for (int i = 0; i < steps.Length; i++)
            steps[i] =
                quantization.Style == QuantizationStyle.ScalarDerived ? Derived(quantization.Steps[0], i)
                : i < quantization.Steps.Count ? quantization.Steps[i]
                : default;
        return steps;
    }

    // Equation E-5: one exponent less for every halving a band is spared.
    private static QuantizationStep Derived(QuantizationStep first, int band) =>
        band == 0 ? first : first with { Exponent = Math.Max(0, first.Exponent - (band - 1) / 3) };

    // A component's COC, QCC and RGN.
    private struct ComponentSegments
    {
        internal CodestreamBlockCoding? Blocks;
        internal CodestreamQuantization? Quantization;
        internal int? RegionShift;
    }
}

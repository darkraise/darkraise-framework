// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.c, src/lib/openjp2/pi.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

internal enum TilePartSplit
{
    None,
    Resolution,
    Layer,
    Component,
}

// Every choice an encode makes, as opj_compress takes them; Jpeg2000EncoderOptions exposes a part.
internal sealed record CodestreamParameters
{
    // At most one of the two is not empty, and at most 100 layers. A ratio of 1 keeps every pass. Both empty: one layer
    // with every pass.
    internal IReadOnlyList<float> Ratios { get; init; } = [];

    // Decibels; 0 in the last place keeps every pass.
    internal IReadOnlyList<float> Decibels { get; init; } = [];

    internal bool Reversible { get; init; } = true;

    // Null: on with three or more components of one size, as opj_compress decides.
    internal bool? MultiComponentTransform { get; init; }

    internal int Levels { get; init; } = 5;

    internal int BlockWidth { get; init; } = 64;

    internal int BlockHeight { get; init; } = 64;

    // Finest resolution first; the last is halved for each coarser one. Empty: 2^15 everywhere.
    internal IReadOnlyList<SizeI> Precincts { get; init; } = [];

    // Null: one tile.
    internal SizeI? TileSize { get; init; }

    internal Jpeg2000Progression Progression { get; init; } = Jpeg2000Progression.LayerResolution;

    internal BlockStyle Style { get; init; }

    internal bool StartMarkers { get; init; }

    internal bool EndMarkers { get; init; }

    internal bool PacketLengths { get; init; }

    // The TLM segment. With it the encoder holds the whole codestream.
    internal bool TilePartLengths { get; init; }

    internal TilePartSplit Split { get; init; }

    // 1 to 7. Null: 2, and in a reversible encode as many as its largest coefficient can need: 3 with the component
    // transform, and more for samples of a few bits. opj_compress has 2 there too, and then writes a picture of hard edges
    // between full colours, or some of 1 or 2 bits, in too few bit-planes, so that it does not come back.
    internal int? GuardBits { get; init; }

    // Empty: no COM segment.
    internal string Comment { get; init; } = "";
}

// Fills samples, area.Width values a row, with component's samples in area of the component. Called for each tile once a
// component.
internal delegate void ComponentReader(int component, RectI area, Span<int> samples);

// Codes a picture as a codestream. Ported from tcd.c, t2.c and j2k.c. Single-threaded; holds one tile's planes and coded
// blocks, and with TilePartLengths every tile's bytes, because their lengths stand in the main header.
internal static class Jpeg2000Encoder
{
    // One component's plane is a single array of 32-bit samples.
    internal static readonly long MostTilePixels = Array.MaxLength / sizeof(int);

    private const int MaxLayers = 100;
    private const int MaxTiles = 65535;
    private const int MaxTileParts = 255;

    // opj_j2k_encoding_validation: at most 32 resolutions.
    private const int MaxLevels = 31;

    private const int DefaultGuardBits = 2;

    // What makes the longest side of a tile, MostTilePixels, a single sample.
    private const int MaxHalvings = 29;

    // BlockEncoder holds 25 bit-planes, which leaves room for what the transforms add.
    private const int MaxPrecision = 16;

    // Every component has Dx and Dy 1. Throws ArgumentException for parameters the format does
    // not allow. output is written front to back and never sought; nothing is written before the first tile is coded.
    // precedingBytes: what counts into a ratio of the file's boxes before the codestream, which leaves out a profile, EXIF
    // and XMP; 0 for a bare codestream. A ratio's budget counts it with the main header, as opj_j2k_update_rates does, so
    // the same options give a JP2 file a slightly smaller codestream.
    // Returns the codestream's length.
    internal static long Encode(
        Stream output,
        SizeI size,
        IReadOnlyList<CodestreamComponent> components,
        ComponentReader reader,
        CodestreamParameters parameters,
        long precedingBytes,
        CancellationToken cancellationToken
    )
    {
        CodestreamHeader header = CreateHeader(size, components, parameters);
        TileCoding coding = CreateCoding(header, parameters);
        int tiles = header.TilesWide * header.TilesHigh;
        string split = GetSplitOrder(parameters);
        int parts = CountTileParts(split, coding);

        var lengths = new (int Tile, uint Length)[parameters.TilePartLengths ? tiles * parts : 0];
        using var mainHeader = new MemoryStream();
        CodestreamWriter.WriteMainHeader(mainHeader, header, coding, lengths, parameters.Comment);
        long total = mainHeader.Length;
        var budget = new LayerBudget(header, coding, parameters, parts, precedingBytes + mainHeader.Length, cancellationToken);

        using MemoryStream? held = parameters.TilePartLengths ? new MemoryStream() : null;
        var tileEncoder = new TileEncoder(components, coding, reader);
        for (int t = 0; t < tiles; t++)
        {
            Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Tile, t, cancellationToken);
            TileLayout layout = TileLayout.Create(header, coding, t, encoding: true, budget: null, cancellationToken);
            CodedTile tile = tileEncoder.Encode(layout, cancellationToken);
            var packets = new PacketWriter(coding, tile);
            var allocator = new RateAllocator(tile, packets, cancellationToken);
            if (parameters.Decibels.Count > 0)
                allocator.AllocateByQuality(parameters.Decibels, GetSquaredPeak(header, layout));
            else
                allocator.AllocateByRate(budget.GetLimits(layout.Area));

            if (t == 0 && held is null)
                mainHeader.WriteTo(output);
            var sequence = new PacketSequence(header, coding, layout, budget: null, cancellationToken);
            bool isMore = sequence.TryNext(out PacketPosition packet);
            for (int part = 0; part < parts; part++)
            {
                for (; isMore && GetTilePart(split, coding, packet) == part; isMore = sequence.TryNext(out packet))
                    packets.Add(packet, cancellationToken);
                uint length = CodestreamWriter.WriteTilePartHeader(
                    held ?? output,
                    t,
                    part,
                    parts,
                    packets.PendingBytes,
                    parameters.PacketLengths ? packets.PendingLengths : []
                );
                packets.WriteTo(held ?? output);
                total += length;
                if (held is not null)
                    lengths[t * parts + part] = (t, length);
            }
        }

        if (held is not null)
        {
            CodestreamWriter.WriteMainHeader(output, header, coding, lengths, parameters.Comment);
            held.WriteTo(output);
        }
        CodestreamWriter.WriteEnd(output);
        return total + 2;
    }

    private static CodestreamHeader CreateHeader(
        SizeI size,
        IReadOnlyList<CodestreamComponent> components,
        CodestreamParameters parameters
    )
    {
        SizeI tile = parameters.TileSize ?? size;
        Require(tile is { Width: > 0, Height: > 0 }, "A tile has at least one pixel a side.");
        var header = new CodestreamHeader(
            new RectI(0, 0, size.Width, size.Height),
            new RectI(0, 0, tile.Width, tile.Height),
            components
        );
        Require(
            (long)header.TilesWide * header.TilesHigh <= MaxTiles,
            $"A JPEG 2000 picture has at most {MaxTiles} tiles; choose larger ones."
        );
        RectI largest = header.TileArea(0);
        Require(
            (long)largest.Width * largest.Height <= MostTilePixels,
            $"A tile of {largest.Width}x{largest.Height} pixels is too large to code at once; choose smaller ones."
        );
        Require(
            components.All(component => component.Precision <= MaxPrecision),
            $"A component is coded with at most {MaxPrecision} bits a sample."
        );
        return header;
    }

    private static TileCoding CreateCoding(CodestreamHeader header, CodestreamParameters parameters)
    {
        IReadOnlyList<CodestreamComponent> components = header.Components;
        Require(
            parameters.Ratios.Count == 0 || parameters.Decibels.Count == 0,
            "The layers are given by ratios or by decibels, not both."
        );
        int layers = Math.Max(1, parameters.Ratios.Count + parameters.Decibels.Count);
        Require(layers <= MaxLayers, $"A picture is coded in at most {MaxLayers} layers.");
        Require(
            parameters.Ratios.Concat(parameters.Decibels).All(value => float.IsFinite(value) && value >= 0),
            "A layer's ratio or decibels are a number of at least 0."
        );
        Require(
            parameters.Levels is >= 0 and <= MaxLevels
                && header.Tile.Width >> parameters.Levels > 0
                && header.Tile.Height >> parameters.Levels > 0,
            $"A tile of {header.Tile.Width}x{header.Tile.Height} pixels cannot be halved {parameters.Levels} times."
        );
        Require(
            IsBlockSide(parameters.BlockWidth)
                && IsBlockSide(parameters.BlockHeight)
                && parameters.BlockWidth * parameters.BlockHeight <= 4096,
            "A code-block's sides are powers of two from 4 to 1024 and it holds at most 4096 samples."
        );
        Require(parameters.Style < BlockStyle.HighThroughput, "Only the first six code-block styles can be written.");
        Require(parameters.GuardBits is null or (>= 1 and <= 7), "One to seven guard bits are used.");
        bool isTransformed = parameters.MultiComponentTransform ?? components.Count >= 3;
        Require(!isTransformed || components.Count >= 3, "The component transform takes three components.");

        int guardBits =
            parameters.GuardBits
            ?? (
                parameters.Reversible
                    ? components.Max(component => ReversibleGuardBits(component.Precision, parameters.Levels, isTransformed))
                    : DefaultGuardBits
            );
        (int, int)[] precincts = GetPrecincts(parameters);
        return new TileCoding
        {
            Progression = parameters.Progression,
            Layers = layers,
            MultiComponentTransform = isTransformed,
            StartMarkers = parameters.StartMarkers,
            EndMarkers = parameters.EndMarkers,
            Components =
            [
                .. components.Select(component => new ComponentCoding
                {
                    Levels = parameters.Levels,
                    BlockWidthLog2 = BitOperations.Log2((uint)parameters.BlockWidth),
                    BlockHeightLog2 = BitOperations.Log2((uint)parameters.BlockHeight),
                    Style = parameters.Style,
                    Reversible = parameters.Reversible,
                    Precincts = precincts,
                    WritesPrecincts = parameters.Precincts.Count > 0,
                    Quantization = parameters.Reversible ? QuantizationStyle.None : QuantizationStyle.ScalarExpounded,
                    GuardBits = guardBits,
                    Steps = ComponentTransform.Steps(parameters.Levels, component.Precision, parameters.Reversible),
                }),
            ],
        };
    }

    // The fewest guard bits whose bit-planes hold every coefficient of samples of precision bits. The component transform
    // makes a value at most twice as large and the 5/3 wavelet 2.95 times, a band's gain apart; beside that, the rounding of
    // its steps adds at most 4.2 at each level that has more than one sample.
    private static int ReversibleGuardBits(int precision, int levels, bool isTransformed)
    {
        double largest = 2.95 * (1 << (isTransformed ? precision : precision - 1)) + 4.2 * Math.Min(levels, MaxHalvings);
        return BitOperations.Log2((uint)largest) + 2 - precision;
    }

    private static bool IsBlockSide(int side) => side is >= 4 and <= 1024 && BitOperations.IsPow2(side);

    // The exponents, coarsest resolution first.
    private static (int Width, int Height)[] GetPrecincts(CodestreamParameters parameters)
    {
        var exponents = new (int Width, int Height)[parameters.Levels + 1];
        IReadOnlyList<SizeI> sizes = parameters.Precincts;
        for (int i = 0; i < exponents.Length; i++)
        {
            int resolution = parameters.Levels - i;
            if (sizes.Count == 0)
            {
                exponents[resolution] = (15, 15);
                continue;
            }
            SizeI size = sizes[Math.Min(i, sizes.Count - 1)];
            Require(
                size is { Width: >= 1 and <= 32768, Height: >= 1 and <= 32768 }
                    && BitOperations.IsPow2(size.Width)
                    && BitOperations.IsPow2(size.Height),
                "A precinct's sides are powers of two from 1 to 32768."
            );
            int halvings = Math.Max(0, i - (sizes.Count - 1));
            exponents[resolution] = (Exponent(size.Width >> halvings), Exponent(size.Height >> halvings));
            Require(
                resolution == 0 || exponents[resolution] is { Width: > 0, Height: > 0 },
                "Only the coarsest resolution can have precincts of one sample a side."
            );
        }
        return exponents;

        // Halved below one sample, a side stays at two, as opj_j2k_setup_encoder has it.
        static int Exponent(int side) => side < 1 ? 1 : BitOperations.Log2((uint)side);
    }

    // The letters of the progression up to the one a new tile-part starts at; empty for one tile-part a tile.
    private static string GetSplitOrder(CodestreamParameters parameters)
    {
        if (parameters.Split == TilePartSplit.None)
            return "";
        string order = parameters.Progression switch
        {
            Jpeg2000Progression.LayerResolution => "LRCP",
            Jpeg2000Progression.ResolutionLayer => "RLCP",
            Jpeg2000Progression.ResolutionPosition => "RPCL",
            Jpeg2000Progression.PositionComponent => "PCRL",
            _ => "CPRL",
        };
        char letter = parameters.Split switch
        {
            TilePartSplit.Resolution => 'R',
            TilePartSplit.Layer => 'L',
            _ => 'C',
        };
        string split = order[..(order.IndexOf(letter) + 1)];
        Require(!split.Contains('P'), $"The order {order} cannot be split into tile-parts at '{letter}'.");
        return split;
    }

    // opj_j2k_get_num_tp.
    private static int CountTileParts(string split, TileCoding coding)
    {
        int parts = 1;
        foreach (char letter in split)
            parts *= CountOf(letter, coding);
        Require(parts <= MaxTileParts, $"A tile has at most {MaxTileParts} tile-parts, not {parts}.");
        return parts;
    }

    // The tile-part a packet belongs to: the split's letters counted like the digits of a number.
    private static int GetTilePart(string split, TileCoding coding, in PacketPosition packet)
    {
        int part = 0;
        foreach (char letter in split)
        {
            int digit =
                letter == 'L' ? packet.Layer
                : letter == 'R' ? packet.Resolution
                : packet.Component;
            part = part * CountOf(letter, coding) + digit;
        }
        return part;
    }

    private static int CountOf(char letter, TileCoding coding) =>
        letter == 'L' ? coding.Layers
        : letter == 'R' ? coding.Components[0].Levels + 1
        : coding.Components.Count;

    // maxSE of opj_tcd_rateallocate.
    private static double GetSquaredPeak(CodestreamHeader header, TileLayout layout)
    {
        double sum = 0;
        for (int c = 0; c < header.Components.Count; c++)
        {
            double peak = (1 << header.Components[c].Precision) - 1.0;
            RectI plane = layout.Components[c].Plane;
            sum += peak * peak * ((double)plane.Width * plane.Height);
        }
        return sum;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new ArgumentException(message);
    }

    // The bytes the ratios leave each layer of a tile (opj_j2k_update_rates), in OpenJPEG's mix of float and double.
    private sealed class LayerBudget
    {
        // Lsot to TNsot and SOD.
        private const int TilePartHeaderBytes = 14;

        private readonly IReadOnlyList<float> _ratios;
        private readonly int _bitsPerPixel;
        private readonly float _partHeaders;
        private readonly float _filePart;
        private readonly long _bufferBytes;

        // headerBytes: everything the file holds before the first tile.
        internal LayerBudget(
            CodestreamHeader header,
            TileCoding coding,
            CodestreamParameters parameters,
            int parts,
            long headerBytes,
            CancellationToken cancellationToken
        )
        {
            _ratios = parameters.Ratios.Count > 0 ? parameters.Ratios : [0];
            _bitsPerPixel = header.Components.Count * header.Components[0].Precision;
            _partHeaders = (float)((parts - 1) * TilePartHeaderBytes) / (float)coding.Layers;
            _filePart = (float)headerBytes / (float)(header.TilesWide * header.TilesHigh);
            _bufferBytes = GetBufferBytes(header, coding, parameters, parts, cancellationToken);
        }

        // area: the tile's. 0 for a layer that takes every pass.
        internal long[] GetLimits(RectI area)
        {
            var rates = new float[_ratios.Count];
            for (int i = 0; i < rates.Length; i++)
                if (_ratios[i] > 1.0)
                    rates[i] =
                        (float)((double)_bitsPerPixel * (uint)area.Width * (uint)area.Height / (_ratios[i] * 8f)) - _partHeaders;

            for (int i = 0; i < rates.Length; i++)
            {
                if (!(rates[i] > 0))
                    continue;
                bool isLast = i > 0 && i == rates.Length - 1;
                rates[i] -= isLast ? _filePart + 2f : _filePart;
                if (i == 0 && rates[i] < 30f)
                    rates[i] = 30f;
                else if (i > 0 && rates[i] < rates[i - 1] + 10f)
                    rates[i] = rates[i - 1] + 20f;
            }
            return [.. rates.Select(rate => rate > 0 ? Math.Min((long)Math.Ceiling(rate), _bufferBytes) : 0)];
        }

        // What OpenJPEG's buffer for a tile has left for packets (m_encoded_tile_size, opj_j2k_write_sod), which also
        // bounds a layer: only a tiny picture of many layers comes near it.
        private static long GetBufferBytes(
            CodestreamHeader header,
            TileCoding coding,
            CodestreamParameters parameters,
            int parts,
            CancellationToken cancellationToken
        )
        {
            // The nominal tile may be far larger than the picture, and its bits more than 64 bits count.
            Int128 bits =
                (Int128)header.Tile.Width * header.Tile.Height * header.Components.Sum(component => (long)component.Precision);
            long samples = (long)Math.Min(uint.MaxValue, (double)bits * 1.4 / 8);
            int componentHeader = 6 + 5 + (parameters.Precincts.Count > 0 ? parameters.Levels + 1 : 0);
            long headers = 12L * parts + 2L * (header.Components.Count - 1) * componentHeader + 13;
            long reserved = 0;
            if (parameters.PacketLengths)
            {
                long packets = GetMostPackets(header, coding, cancellationToken);
                headers += 5 * packets;
                reserved = 6 * ((packets + 16381) / 16382) + headers + 1;
                headers += reserved;
            }
            long buffer = Math.Min(uint.MaxValue, samples + 500 + headers);
            return buffer - 12 - 4 - reserved;
        }

        // opj_get_encoding_packet_count of the tile that has most, every resolution counted as the one with most
        // precincts.
        private static long GetMostPackets(CodestreamHeader header, TileCoding coding, CancellationToken cancellationToken)
        {
            long most = 0;
            for (int t = 0; t < header.TilesWide * header.TilesHigh; t++)
            {
                TileLayout layout = TileLayout.Create(header, coding, t, encoding: true, budget: null, cancellationToken);
                foreach (TileComponentLayout component in layout.Components)
                foreach (ResolutionLayout resolution in component.Resolutions)
                    most = Math.Max(most, (long)resolution.PrecinctsWide * resolution.PrecinctsHigh);
            }
            return most * coding.Layers * header.Components.Count * (coding.Components[0].Levels + 1);
        }
    }
}

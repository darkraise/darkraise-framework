using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The tile decoder reads back what the encoder wrote: each block's mode info as ModeInfoWriter coded it and each
// coded transform block's levels, size and type as CoefficientWriter coded them, across the encoder's settings
// matrix (search speeds, layouts, depths, quantizers, lossless, the forced seams, mixed mode info, two tiles).
public sealed class ModeInfoRoundTripTests
{
    internal static readonly Case[] Cases = BuildCases();

    public static TheoryData<int> CaseIndexes => [.. Enumerable.Range(0, Cases.Length)];

    [Theory]
    [MemberData(nameof(CaseIndexes))]
    public void Decoded_mode_info_and_levels_equal_what_the_encoder_wrote(int index)
    {
        Case test = Cases[index];
        var written = new List<(int R, int C, BlockModeInfo Mode)>();
        var coefficients = new List<WrittenTransform>();
        Av1FrameEncoder.BlockHook = (r, c, mi) => written.Add((r, c, mi));
        Av1FrameEncoder.CoefficientHook = (plane, txSize, txType, levels, eob) =>
            coefficients.Add(new WrittenTransform(plane, txSize, txType, levels, eob));
        Av1EncodedFrame encoded;
        try
        {
            encoded = Av1FrameEncoder.Encode(Pattern(test), test.Settings, CancellationToken.None);
        }
        finally
        {
            Av1FrameEncoder.BlockHook = null;
            Av1FrameEncoder.CoefficientHook = null;
        }

        Assert.NotEmpty(written);
        if (test.Settings.ForcedSkip != true)
            Assert.Contains(coefficients, t => t.Eob > 0);
        Recorder decoded = Decode(encoded, out int tiles);
        Assert.Equal(test.Tiles, tiles);

        Assert.True(
            written.Count == decoded.Blocks.Count,
            $"{test.Name}: {written.Count} blocks written, {decoded.Blocks.Count} read"
        );
        bool chroma = test.Settings.Layout != Av1ChromaLayout.Mono;
        for (int i = 0; i < written.Count; i++)
        {
            (int r, int c, BlockModeInfo expected) = written[i];
            BlockInfo block = decoded.Blocks[i];
            string where = $"{test.Name}: block {i} at ({r}, {c})";
            Assert.True(block.MiRow == r && block.MiCol == c, $"{where} was read at ({block.MiRow}, {block.MiCol})");
            AssertCoded(expected, block, chroma, where);
        }

        TransformRead[] coded = [.. decoded.Transforms.Where(t => !t.Block.Mode.Skip)];
        Assert.True(
            coefficients.Count == coded.Length,
            $"{test.Name}: {coefficients.Count} transform blocks written, {coded.Length} read"
        );
        for (int i = 0; i < coded.Length; i++)
        {
            WrittenTransform expected = coefficients[i];
            TransformRead actual = coded[i];
            string where =
                $"{test.Name}: transform block {i} (plane {actual.Plane} at ({actual.X}, {actual.Y}) of the block at "
                + $"({actual.Block.MiRow}, {actual.Block.MiCol}))";
            Assert.True(expected.Plane == actual.Plane, $"{where}: plane {expected.Plane} written");
            Assert.True(expected.TxSize == actual.TxSize, $"{where}: {expected.TxSize} written, {actual.TxSize} read");
            Assert.True(expected.Eob == actual.Eob, $"{where}: eob {expected.Eob} written, {actual.Eob} read");
            if (expected.Eob > 0)
                Assert.True(expected.TxType == actual.TxType, $"{where}: {expected.TxType} written, {actual.TxType} read");
            int[] none = new int[expected.Levels.Length];
            Assert.True(
                expected.Levels.AsSpan().SequenceEqual(actual.Eob > 0 ? actual.Levels : none),
                $"{where}: the levels differ"
            );
        }

        Assert.All(decoded.Transforms.Where(t => t.Block.Mode.Skip), t => Assert.Equal(0, t.Eob));
    }

    [Theory]
    [InlineData(0, 0, 8, 0)]
    [InlineData(3, 0, 8, 3)]
    [InlineData(1, 3, 8, 4)]
    [InlineData(2, 3, 8, 2)]
    [InlineData(7, 3, 8, 7)]
    [InlineData(0, 7, 8, 7)]
    [InlineData(1, 6, 8, 7)]
    [InlineData(2, 6, 8, 5)]
    [InlineData(0, 4, 5, 4)]
    public void Negative_deinterleave_matches_libaom(int diff, int reference, int max, int expected) =>
        Assert.Equal(expected, ModeInfoReader.NegDeinterleave(diff, reference, max));

    // What ModeInfoWriter.WriteBlock codes for the block: chroma modes only on a chroma reference, angle deltas only
    // where av1_use_angle_delta and the mode are directional, CfL alphas only for UV_CFL_PRED.
    private static void AssertCoded(BlockModeInfo expected, BlockInfo block, bool chroma, string where)
    {
        BlockModeInfo actual = block.Mode;
        Assert.True(expected.Size == actual.Size, $"{where}: {expected.Size} written, {actual.Size} read");
        Assert.True(expected.Skip == actual.Skip, $"{where}: skip {expected.Skip} written");
        Assert.True(expected.YMode == actual.YMode, $"{where}: {expected.YMode} written, {actual.YMode} read");
        Assert.True(expected.YAngleDelta == actual.YAngleDelta, $"{where}: y angle delta {expected.YAngleDelta} written");
        Assert.True(expected.Filter == actual.Filter, $"{where}: filter {expected.Filter} written, {actual.Filter} read");
        Assert.True(expected.TxSize == actual.TxSize, $"{where}: {expected.TxSize} written, {actual.TxSize} read");
        if (!chroma || !block.ChromaReference)
            return;
        Assert.True(expected.UvMode == actual.UvMode, $"{where}: {expected.UvMode} written, {actual.UvMode} read");
        Assert.True(expected.UvAngleDelta == actual.UvAngleDelta, $"{where}: uv angle delta {expected.UvAngleDelta} written");
        if (expected.UvMode != UvPredictionMode.Cfl)
            return;
        Assert.True(
            expected.CflAlphaIndex == actual.CflAlphaIndex && expected.CflAlphaSigns == actual.CflAlphaSigns,
            $"{where}: CfL alphas ({expected.CflAlphaIndex}, {expected.CflAlphaSigns}) written"
        );
    }

    // The encoder's sequence header and frame OBUs through the readers and the tile decoder.
    private static Recorder Decode(Av1EncodedFrame encoded, out int tiles)
    {
        SequenceHeader? sequence = null;
        for (int at = 0; at < encoded.SequenceHeaderObu.Length; )
        {
            Obu obu = ObuReader.Read(encoded.SequenceHeaderObu, at);
            if (obu.Type == ObuType.SequenceHeader)
                sequence = SequenceHeaderReader.Read(encoded.SequenceHeaderObu.AsSpan(obu.PayloadOffset, obu.PayloadLength));
            at = obu.End;
        }

        Assert.NotNull(sequence);
        var recorder = new Recorder();
        byte[] data = encoded.FrameObus;
        tiles = 0;
        for (int at = 0; at < data.Length; )
        {
            Obu obu = ObuReader.Read(data, at);
            at = obu.End;
            if (obu.Type != ObuType.Frame)
                continue;
            ReadOnlySpan<byte> payload = data.AsSpan(obu.PayloadOffset, obu.PayloadLength);
            FrameHeader header = FrameHeaderReader.Read(
                payload,
                sequence,
                new FrameHeaderState(),
                obu.TemporalId,
                obu.SpatialId,
                frameObu: true,
                out int headerBytes
            );
            TileGroup group = FrameHeaderReader.ReadTileGroup(payload, headerBytes, header, 0, tileStartImplicit: true);
            var decoder = new TileDecoder(sequence, header, recorder);
            for (int tile = group.Start; tile <= group.End; tile++)
            {
                (int offset, int length) = group.Tiles[tile - group.Start];
                decoder.DecodeTile(data, obu.PayloadOffset + offset, length, tile, CancellationToken.None);
                tiles++;
            }
        }

        return recorder;
    }

    internal static Av1Picture Pattern(Case test)
    {
        Av1EncodeSettings settings = test.Settings;
        (int subX, int subY) = Av1SequenceHeader.Subsampling(settings.Layout);
        Av1Plane Plane(int width, int height, int salt)
        {
            var plane = new Av1Plane(width, height, settings.BitDepth);
            int maximum = (1 << settings.BitDepth) - 1;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint noise = (uint)((x * 7919) ^ (y * 104729) ^ (salt * 1299709)) * 2654435761u;
                    double gradient = (x + y * 0.5 + salt * 31) / (width + height) * maximum;
                    int value = (int)gradient + (int)(noise >> 26) * (maximum >> 7) - (maximum >> 3);
                    plane.Samples[y * width + x] = (ushort)Math.Clamp(value, 0, maximum);
                }
            }

            return plane;
        }

        Av1Plane luma = Plane(test.Width, test.Height, 0);
        if (settings.Layout == Av1ChromaLayout.Mono)
            return new Av1Picture(luma, null, null, settings.Layout);
        int chromaWidth = (test.Width + subX) >> subX;
        int chromaHeight = (test.Height + subY) >> subY;
        return new Av1Picture(luma, Plane(chromaWidth, chromaHeight, 1), Plane(chromaWidth, chromaHeight, 2), settings.Layout);
    }

    private static Case[] BuildCases()
    {
        var cases = new List<Case>();
        Av1ChromaLayout[] layouts = [Av1ChromaLayout.Mono, Av1ChromaLayout.Y420, Av1ChromaLayout.Y422, Av1ChromaLayout.Y444];
        foreach (Av1ChromaLayout layout in layouts)
        {
            foreach (int depth in new[] { 8, 10, 12 })
            {
                cases.Add(
                    new(
                        $"speed 9 {layout} {depth}-bit q128",
                        200,
                        136,
                        new()
                        {
                            Speed = 9,
                            BaseQIndex = 128,
                            BitDepth = depth,
                            Layout = layout,
                        }
                    )
                );
                cases.Add(
                    new(
                        $"mixed {layout} {depth}-bit q100",
                        136,
                        72,
                        new()
                        {
                            BaseQIndex = 100,
                            BitDepth = depth,
                            Layout = layout,
                            MixedModeInfo = (int)layout * 3 + depth,
                        }
                    )
                );
            }
        }

        cases.Add(new("speed 6 Y420 8-bit q128", 136, 72, new() { Speed = 6, BaseQIndex = 128 }));
        cases.Add(
            new(
                "speed 6 Mono 10-bit q60",
                136,
                72,
                new()
                {
                    Speed = 6,
                    BaseQIndex = 60,
                    BitDepth = 10,
                    Layout = Av1ChromaLayout.Mono,
                }
            )
        );
        cases.Add(
            new(
                "speed 6 Y444 8-bit q200",
                136,
                72,
                new()
                {
                    Speed = 6,
                    BaseQIndex = 200,
                    Layout = Av1ChromaLayout.Y444,
                }
            )
        );
        cases.Add(new("speed 9 Y420 8-bit q20", 136, 72, new() { Speed = 9, BaseQIndex = 20 }));
        cases.Add(
            new(
                "speed 9 Y444 8-bit q250",
                136,
                72,
                new()
                {
                    Speed = 9,
                    BaseQIndex = 250,
                    Layout = Av1ChromaLayout.Y444,
                }
            )
        );

        cases.Add(new("lossless speed 9 Y420 8-bit", 136, 72, new() { Speed = 9, Lossless = true }));
        cases.Add(
            new(
                "lossless speed 9 Y444 10-bit",
                136,
                72,
                new()
                {
                    Speed = 9,
                    Lossless = true,
                    BitDepth = 10,
                    Layout = Av1ChromaLayout.Y444,
                }
            )
        );
        cases.Add(
            new(
                "lossless mixed Mono 8-bit",
                136,
                72,
                new()
                {
                    Lossless = true,
                    Layout = Av1ChromaLayout.Mono,
                    MixedModeInfo = 7,
                }
            )
        );
        cases.Add(
            new(
                "lossless mixed Y420 12-bit",
                136,
                72,
                new()
                {
                    Lossless = true,
                    BitDepth = 12,
                    MixedModeInfo = 8,
                }
            )
        );

        foreach (BlockSize size in Enum.GetValues<BlockSize>())
        {
            if (BlockSizes.Width(size) > 64 || BlockSizes.Height(size) > 64)
                continue;
            bool sideOfFour = BlockSizes.Width(size) == 4 || BlockSizes.Height(size) == 4;
            Av1ChromaLayout layout = sideOfFour ? Av1ChromaLayout.Y444 : Av1ChromaLayout.Y420;
            if (layout == Av1ChromaLayout.Y420 && BlockSizes.PlaneSize(size, 1, 1) is null)
                continue;
            int depth = ModeInfoWriter.MaxTxDepth(size);
            cases.Add(
                new(
                    $"forced {size} depth {depth} {layout}",
                    128,
                    64,
                    new()
                    {
                        BaseQIndex = 90,
                        Layout = layout,
                        ForcedBlock = (size, depth),
                    }
                )
            );
        }

        (TxSize, TxType)[] transforms =
        [
            (TxSize.Tx64x64, TxType.DctDct),
            (TxSize.Tx64x16, TxType.DctDct),
            (TxSize.Tx16x64, TxType.DctDct),
            (TxSize.Tx32x32, TxType.DctDct),
            (TxSize.Tx16x16, TxType.Idtx),
            (TxSize.Tx16x8, TxType.AdstAdst),
            (TxSize.Tx8x8, TxType.VDct),
            (TxSize.Tx4x8, TxType.HDct),
            (TxSize.Tx4x16, TxType.AdstDct),
            (TxSize.Tx16x4, TxType.HDct),
        ];
        foreach ((TxSize size, TxType type) in transforms)
            cases.Add(
                new(
                    $"forced transform {size} {type}",
                    128,
                    64,
                    new()
                    {
                        BaseQIndex = 60,
                        Layout = Av1ChromaLayout.Mono,
                        ForcedTransform = (size, type),
                    }
                )
            );

        cases.Add(new("forced skip Y420", 136, 72, new() { BaseQIndex = 128, ForcedSkip = true }));
        cases.Add(
            new(
                "forced D45 and CfL Y420",
                128,
                64,
                new()
                {
                    BaseQIndex = 128,
                    ForcedBlock = (BlockSize.Block16x16, 1),
                    ForcedMode = (PredictionMode.D45, 3, null),
                    ForcedUvMode = (UvPredictionMode.Cfl, 0, 5, -7),
                }
            )
        );
        cases.Add(
            new(
                "forced filter intra and V Y444",
                128,
                64,
                new()
                {
                    BaseQIndex = 128,
                    Layout = Av1ChromaLayout.Y444,
                    ForcedBlock = (BlockSize.Block32x16, 0),
                    ForcedMode = (PredictionMode.Dc, 0, FilterIntraMode.Paeth),
                    ForcedUvMode = (UvPredictionMode.V, -2, 0, 0),
                }
            )
        );
        cases.Add(
            new(
                "two tiles speed 9 Mono 8-bit",
                4160,
                64,
                new()
                {
                    Speed = 9,
                    BaseQIndex = 128,
                    Layout = Av1ChromaLayout.Mono,
                },
                2
            )
        );
        return [.. cases];
    }

    internal sealed record Case(string Name, int Width, int Height, Av1EncodeSettings Settings, int Tiles = 1);

    private sealed record WrittenTransform(int Plane, TxSize TxSize, TxType TxType, int[] Levels, int Eob);

    private sealed record TransformRead(
        BlockInfo Block,
        int Plane,
        int X,
        int Y,
        TxSize TxSize,
        TxType TxType,
        int[] Levels,
        int Eob
    );

    private sealed class Recorder : ITileBlockVisitor
    {
        internal List<BlockInfo> Blocks { get; } = [];

        internal List<TransformRead> Transforms { get; } = [];

        public void Block(BlockInfo block) => Blocks.Add(block);

        public void TransformBlock(
            BlockInfo block,
            int plane,
            int x,
            int y,
            TxSize txSize,
            TxType txType,
            ReadOnlySpan<int> coefficients,
            int eob
        ) => Transforms.Add(new TransformRead(block, plane, x, y, txSize, txType, coefficients.ToArray(), eob));

        public void BlockDone(BlockInfo block) { }
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class PacketSequenceTests
{
    [Theory]
    [InlineData("order-lrcp")]
    [InlineData("order-rlcp")]
    [InlineData("order-rpcl")]
    [InlineData("order-pcrl")]
    [InlineData("order-cprl")]
    [InlineData("order-lrcp-subsampled")]
    [InlineData("order-rlcp-subsampled")]
    [InlineData("order-rpcl-subsampled")]
    [InlineData("order-pcrl-subsampled")]
    [InlineData("order-cprl-subsampled")]
    [InlineData("tiles-lossy")]
    [InlineData("tiles-offset")]
    [InlineData("tiles-offset-lossy")]
    [InlineData("tiles-offset-subsampled")]
    [InlineData("tiles-tiny")]
    [InlineData("precincts-small")]
    [InlineData("progression-change")]
    [InlineData("grid-mixed")]
    public void The_packets_of_a_corpus_file_follow_the_standards_loops(string id)
    {
        CodestreamIndex index = CodestreamBytes.ReadCase(id);
        for (int tile = 0; tile < index.Tiles.Count; tile++)
            Assert.Equal(
                Standard(index.Header, index.Tiles[tile].Coding, tile),
                All(index.Header, index.Tiles[tile].Coding, tile)
            );
    }

    // Every progression over precincts of a few samples, samplings that are not multiples of each other and a tile that
    // begins off every grid.
    [Theory]
    [InlineData((int)Jpeg2000Progression.LayerResolution)]
    [InlineData((int)Jpeg2000Progression.ResolutionLayer)]
    [InlineData((int)Jpeg2000Progression.ResolutionPosition)]
    [InlineData((int)Jpeg2000Progression.PositionComponent)]
    [InlineData((int)Jpeg2000Progression.ComponentPosition)]
    public void Uneven_samplings_and_levels_follow_the_standards_loops(int progression)
    {
        var header = new CodestreamHeader(
            new RectI(5, 7, 70, 50),
            new RectI(3, 2, 31, 29),
            [new(2, 3, 8, false), new(3, 2, 8, false), new(1, 1, 8, false), new(5, 1, 8, false)]
        );
        TileCoding coding = Tile(
            (Jpeg2000Progression)progression,
            2,
            Component((1, 2), (2, 2), (3, 1)),
            Component((0, 0), (1, 1)),
            Component((2, 2), (1, 3), (3, 3), (4, 2)),
            Component((15, 15))
        );
        for (int tile = 0; tile < header.TilesWide * header.TilesHigh; tile++)
        {
            List<PacketPosition> packets = All(header, coding, tile);
            Assert.Equal(Standard(header, coding, tile), packets);
            Assert.Equal(packets.Count, packets.Distinct().Count());
        }
    }

    [Fact]
    public void A_small_tiles_orders_are_these()
    {
        // Two components, one of them at half the width; resolution 1 of the first has two precincts.
        var header = new CodestreamHeader(
            new RectI(0, 0, 8, 4),
            new RectI(0, 0, 8, 4),
            [new(1, 1, 8, false), new(2, 1, 8, false)]
        );
        ComponentCoding component = Component((2, 2), (2, 2));
        string Order(Jpeg2000Progression progression) =>
            string.Join(
                ' ',
                All(header, Tile(progression, 2, component, component), 0)
                    .Select(p => $"{p.Component}{p.Resolution}{p.Precinct}{p.Layer}")
            );

        Assert.Equal("0000 1000 0100 0110 1100 0001 1001 0101 0111 1101", Order(Jpeg2000Progression.LayerResolution));
        Assert.Equal("0000 1000 0001 1001 0100 0110 1100 0101 0111 1101", Order(Jpeg2000Progression.ResolutionLayer));
        Assert.Equal("0000 0001 1000 1001 0100 0101 1100 1101 0110 0111", Order(Jpeg2000Progression.ResolutionPosition));
        Assert.Equal("0000 0001 0100 0101 1000 1001 1100 1101 0110 0111", Order(Jpeg2000Progression.PositionComponent));
        Assert.Equal("0000 0001 0100 0101 0110 0111 1000 1001 1100 1101", Order(Jpeg2000Progression.ComponentPosition));
    }

    [Fact]
    public void A_packet_two_progression_changes_cover_comes_once()
    {
        var header = new CodestreamHeader(
            new RectI(0, 0, 32, 32),
            new RectI(0, 0, 32, 32),
            [new(1, 1, 8, false), new(1, 1, 8, false)]
        );
        ComponentCoding component = Component((3, 3), (3, 3), (3, 3));
        TileCoding coding = Tile(Jpeg2000Progression.LayerResolution, 4, component, component) with
        {
            Changes =
            [
                new ProgressionChange(0, 0, 2, 2, 1, Jpeg2000Progression.ResolutionPosition),
                new ProgressionChange(1, 0, 3, 3, 2, Jpeg2000Progression.ComponentPosition),
                // Ends past what the tile has.
                new ProgressionChange(0, 0, 65535, 33, 16384, Jpeg2000Progression.LayerResolution),
                new ProgressionChange(0, 0, 65535, 33, 16384, Jpeg2000Progression.ResolutionLayer),
            ],
        };
        List<PacketPosition> packets = All(header, coding, 0);
        Assert.Equal(Standard(header, coding, 0), packets);
        // Precincts 1, 4 and 16 of two components in four layers.
        Assert.Equal(168, packets.Count);
        Assert.Equal(168, packets.Distinct().Count());
    }

    // As many changes as packets there are, over a hundred times what a tile usually has.
    [Fact]
    public void An_order_spelled_out_change_by_change_is_the_same_order()
    {
        var header = new CodestreamHeader(
            new RectI(0, 0, 64, 64),
            new RectI(0, 0, 64, 64),
            [new(1, 1, 8, false), new(1, 1, 8, false), new(1, 1, 8, false)]
        );
        ComponentCoding component = Component((15, 15), (15, 15), (15, 15), (15, 15), (15, 15));
        TileCoding coding = Tile(Jpeg2000Progression.LayerResolution, 200, component, component, component);
        TileCoding spelled = coding with
        {
            Changes =
            [
                .. from layer in Enumerable.Range(0, 200)
                from resolution in Enumerable.Range(0, 5)
                from c in Enumerable.Range(0, 3)
                select new ProgressionChange(
                    resolution,
                    c,
                    layer + 1,
                    resolution + 1,
                    c + 1,
                    Jpeg2000Progression.ResolutionLayer
                ),
            ],
        };
        Assert.Equal(All(header, coding, 0), All(header, spelled, 0));
    }

    [Fact]
    public void Its_making_stops_when_it_is_cancelled()
    {
        var header = new CodestreamHeader(new RectI(0, 0, 8, 8), new RectI(0, 0, 8, 8), [new(1, 1, 8, false)]);
        TileCoding coding = Tile(Jpeg2000Progression.LayerResolution, 1, Component((15, 15)));
        TileLayout layout = TileLayout.Create(header, coding, 0, false, null);
        Assert.Throws<OperationCanceledException>(() =>
            new PacketSequence(header, coding, layout, null, new CancellationToken(true))
        );
    }

    [Fact]
    public void Changes_that_give_no_packet_stop_when_they_are_cancelled()
    {
        var header = new CodestreamHeader(new RectI(0, 0, 8, 8), new RectI(0, 0, 8, 8), [new(1, 1, 8, false)]);
        TileCoding coding = Tile(Jpeg2000Progression.LayerResolution, 1, Component((15, 15))) with
        {
            Changes = [.. Enumerable.Repeat(new ProgressionChange(1, 0, 1, 1, 1, Jpeg2000Progression.LayerResolution), 3)],
        };
        using var cancellation = new CancellationTokenSource();
        TileLayout layout = TileLayout.Create(header, coding, 0, false, null);
        Assert.False(new PacketSequence(header, coding, layout, null, cancellation.Token).TryNext(out _));
        var sequence = new PacketSequence(header, coding, layout, null, cancellation.Token);
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => sequence.TryNext(out _));
    }

    [Fact]
    public void Packets_no_progression_change_covers_are_left_out()
    {
        var header = new CodestreamHeader(new RectI(0, 0, 8, 8), new RectI(0, 0, 8, 8), [new(1, 1, 8, false)]);
        TileCoding coding = Tile(Jpeg2000Progression.LayerResolution, 3, Component((15, 15), (15, 15))) with
        {
            Changes = [new ProgressionChange(1, 0, 2, 2, 1, Jpeg2000Progression.LayerResolution)],
        };
        Assert.Equal([new(0, 1, 0, 0), new(0, 1, 0, 1)], All(header, coding, 0));
    }

    [Fact]
    public void A_resolution_without_samples_has_no_packets()
    {
        // One sample at 1, 1: the resolution below it holds none.
        var header = new CodestreamHeader(new RectI(1, 1, 1, 1), new RectI(0, 0, 8, 8), [new(1, 1, 8, false)]);
        TileCoding coding = Tile(Jpeg2000Progression.LayerResolution, 1, Component((15, 15), (15, 15)));
        Assert.Equal(new RectI(1, 1, 0, 0), TileLayout.Create(header, coding, 0, false, null).Components[0].Resolutions[0].Area);
        Assert.Equal([new(0, 1, 0, 0)], All(header, coding, 0));
    }

    [Fact]
    public void Layers_cost_no_memory()
    {
        var header = new CodestreamHeader(new RectI(0, 0, 64, 64), new RectI(0, 0, 64, 64), [new(1, 1, 8, false)]);
        TileCoding coding = Tile(Jpeg2000Progression.LayerResolution, 65535, Component((2, 2)));
        TileLayout layout = TileLayout.Create(header, coding, 0, false, null);
        var budget = new Jpeg2000Budget(new DecodeLimits { MaxDecompressedBytes = 192 });
        var sequence = new PacketSequence(header, coding, layout, budget);
        Assert.Equal(192, budget.Held);
        Assert.Equal(192, sequence.ChargedBytes);
        Assert.Throws<LimitExceededException>(() => new PacketSequence(header, coding, layout, budget));

        long before = GC.GetAllocatedBytesForCurrentThread();
        long count = 0;
        PacketPosition last = default;
        while (sequence.TryNext(out PacketPosition position))
        {
            last = position;
            count++;
        }
        Assert.Equal(256L * 65535, count);
        Assert.Equal(new PacketPosition(0, 0, 255, 65534), last);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
        Assert.False(sequence.TryNext(out _));
    }

    private static List<PacketPosition> All(CodestreamHeader header, TileCoding coding, int tile)
    {
        TileLayout layout = TileLayout.Create(header, coding, tile, false, null);
        var sequence = new PacketSequence(header, coding, layout, null);
        var packets = new List<PacketPosition>();
        while (sequence.TryNext(out PacketPosition position))
            packets.Add(position);
        return packets;
    }

    // ITU-T T.800 B.12.1 as it is written: every position of the tile is tried, and a precinct is the next one of its
    // resolution. B.12.2: a packet that has already been given is left out.
    private static List<PacketPosition> Standard(CodestreamHeader header, TileCoding coding, int tile)
    {
        RectI area = header.TileArea(tile);
        int components = header.Components.Count;
        int resolutions = coding.Components.Max(component => component.Levels) + 1;
        IReadOnlyList<ProgressionChange> changes =
            coding.Changes.Count > 0
                ? coding.Changes
                : [new ProgressionChange(0, 0, coding.Layers, resolutions, components, coding.Progression)];
        var packets = new List<PacketPosition>();
        var given = new HashSet<PacketPosition>();
        foreach (ProgressionChange change in changes)
        {
            int layers = Math.Min(change.LayerEnd, coding.Layers);
            int[] rs = [.. Range(change.ResolutionStart, Math.Min(change.ResolutionEnd, resolutions))];
            int[] cs = [.. Range(change.ComponentStart, Math.Min(change.ComponentEnd, components))];
            var positions = from y in Range(area.Y, area.Bottom) from x in Range(area.X, area.Right) select (X: x, Y: y);
            var next = new int[components, resolutions];
            switch (change.Progression)
            {
                case Jpeg2000Progression.LayerResolution:
                    foreach (int layer in Range(0, layers))
                    foreach (int r in rs)
                    foreach (int c in cs)
                    foreach (int k in Range(0, Precincts(c, r)))
                        Give(c, r, k, layer);
                    break;
                case Jpeg2000Progression.ResolutionLayer:
                    foreach (int r in rs)
                    foreach (int layer in Range(0, layers))
                    foreach (int c in cs)
                    foreach (int k in Range(0, Precincts(c, r)))
                        Give(c, r, k, layer);
                    break;
                case Jpeg2000Progression.ResolutionPosition:
                    foreach (int r in rs)
                    foreach (var (x, y) in positions)
                    foreach (int c in cs)
                        Position(c, r, x, y);
                    break;
                case Jpeg2000Progression.PositionComponent:
                    foreach (var (x, y) in positions)
                    foreach (int c in cs)
                    foreach (int r in rs)
                        Position(c, r, x, y);
                    break;
                case Jpeg2000Progression.ComponentPosition:
                    foreach (int c in cs)
                    foreach (var (x, y) in positions)
                    foreach (int r in rs)
                        Position(c, r, x, y);
                    break;
            }

            void Position(int c, int r, int x, int y)
            {
                if (r > coding.Components[c].Levels)
                    return;
                int spared = coding.Components[c].Levels - r;
                var (width, height) = coding.Components[c].Precincts[r];
                if (
                    Starts(y, area.Y, header.Components[c].Dy, height, spared)
                    && Starts(x, area.X, header.Components[c].Dx, width, spared)
                    && next[c, r] < Precincts(c, r)
                )
                {
                    int k = next[c, r]++;
                    foreach (int layer in Range(0, layers))
                        Give(c, r, k, layer);
                }
            }
        }
        return packets;

        void Give(int c, int r, int k, int layer)
        {
            var packet = new PacketPosition(c, r, k, layer);
            if (given.Add(packet))
                packets.Add(packet);
        }

        // Equation B-16.
        int Precincts(int c, int r)
        {
            if (r > coding.Components[c].Levels)
                return 0;
            int spared = coding.Components[c].Levels - r;
            var (width, height) = coding.Components[c].Precincts[r];
            return Along(area.X, area.Right, header.Components[c].Dx, width, spared)
                * Along(area.Y, area.Bottom, header.Components[c].Dy, height, spared);
        }

        static int Along(int start, int end, int sampling, int precinct, int spared)
        {
            int first = Edge(start, sampling, spared);
            int last = Edge(end, sampling, spared);
            return last > first ? Divide(last, 1 << precinct) - first / (1 << precinct) : 0;
        }

        static bool Starts(int position, int start, int sampling, int precinct, int spared) =>
            position % ((long)sampling << (precinct + spared)) == 0
            || position == start && ((long)Edge(start, sampling, spared) << spared) % (1L << (precinct + spared)) != 0;

        // Equations B-12 and B-14.
        static int Edge(int position, int sampling, int spared) => Divide(Divide(position, sampling), 1 << spared);

        static int Divide(int value, int divisor) => (value + divisor - 1) / divisor;

        static IEnumerable<int> Range(int start, int end) => Enumerable.Range(start, Math.Max(0, end - start));
    }

    private static ComponentCoding Component(params (int Width, int Height)[] precincts) =>
        new()
        {
            Levels = precincts.Length - 1,
            BlockWidthLog2 = 2,
            BlockHeightLog2 = 2,
            Style = BlockStyle.None,
            Reversible = true,
            Precincts = precincts,
            Quantization = QuantizationStyle.None,
            GuardBits = 2,
            Steps = new QuantizationStep[3 * precincts.Length - 2],
        };

    private static TileCoding Tile(Jpeg2000Progression progression, int layers, params ComponentCoding[] components) =>
        new()
        {
            Progression = progression,
            Layers = layers,
            MultiComponentTransform = false,
            Components = components,
        };
}

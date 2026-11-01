namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class BuildCompactTests
{
    private static BuildVertex V(int i) => new(i, i * 0.5f, 0, i / 1000f, 1 - i / 1000f, 0);

    private static BuildFile Table(int vertices, params (uint Hash, (uint Start, uint Count)[] Frames)[] symbols)
    {
        var build = new BuildFile { Name = "compact" };
        build.AtlasNames.Add("atlas-0.tex");
        for (int i = 0; i < vertices; i++)
            build.Vertices.Add(V(i));
        foreach (var (hash, frames) in symbols)
        {
            var symbol = new BuildSymbol { NameHash = hash };
            for (int n = 0; n < frames.Length; n++)
                symbol.Frames.Add(
                    new BuildSymbolFrame
                    {
                        FrameNumber = (uint)n,
                        Duration = 1,
                        Width = 10,
                        Height = 10,
                        VertexStart = frames[n].Start,
                        VertexCount = frames[n].Count,
                    }
                );
            build.Symbols.Add(symbol);
        }
        return build;
    }

    private static List<BuildVertex> Range(BuildFile b, BuildSymbolFrame f) =>
        b.Vertices.Skip((int)f.VertexStart).Take((int)f.VertexCount).ToList();

    [Fact]
    public void DropsUnreferencedVertices_AndWritesRangesInSymbolAndFrameOrder()
    {
        var build = Table(60, (7, [(30, 6), (6, 12)]), (3, [(48, 6)]));

        var compact = BuildEditing.Compact(build);

        Assert.Equal(24, compact.Vertices.Count);
        Assert.Equal([7u, 3u], compact.Symbols.Select(s => s.NameHash));
        var f = compact.Symbols[0].Frames;
        Assert.Equal((0u, 6u), (f[0].VertexStart, f[0].VertexCount));
        Assert.Equal((6u, 12u), (f[1].VertexStart, f[1].VertexCount));
        Assert.Equal(18u, compact.Symbols[1].Frames[0].VertexStart);
        Assert.Equal(Range(build, build.Symbols[0].Frames[0]), Range(compact, f[0]));
        Assert.Equal(Range(build, build.Symbols[0].Frames[1]), Range(compact, f[1]));
        Assert.Equal(Range(build, build.Symbols[1].Frames[0]), Range(compact, compact.Symbols[1].Frames[0]));
    }

    [Fact]
    public void WritesASharedRangeOncePerFrame()
    {
        var build = Table(18, (1, [(0, 6), (0, 6)]), (2, [(0, 6), (12, 6)]));

        var compact = BuildEditing.Compact(build);

        Assert.Equal(24, compact.Vertices.Count);
        var frames = compact.Symbols.SelectMany(s => s.Frames).ToList();
        Assert.Equal([0u, 6u, 12u, 18u], frames.Select(x => x.VertexStart));
        var sources = build.Symbols.SelectMany(s => s.Frames).ToList();
        for (int i = 0; i < frames.Count; i++)
            Assert.Equal(Range(build, sources[i]), Range(compact, frames[i]));
    }

    [Fact]
    public void TotalEqualsTheSumOfFrameCounts_AsKraneRequires()
    {
        BuildFile[] tables =
        [
            Table(18, (1, [(0, 6), (0, 6)]), (2, [(0, 6), (12, 6)])),
            Table(18, (1, [(0, 12), (6, 12)])),
            Table(60, (7, [(30, 6), (6, 12)]), (3, [(48, 6)])),
        ];
        foreach (var table in tables)
        {
            var compact = BuildEditing.Compact(table);

            Assert.Equal(compact.Symbols.SelectMany(s => s.Frames).Sum(f => (long)f.VertexCount), compact.Vertices.Count);
            uint running = 0;
            foreach (var frame in compact.Symbols.SelectMany(s => s.Frames))
            {
                Assert.Equal(running, frame.VertexStart);
                running += frame.VertexCount;
            }
        }
    }

    [Fact]
    public void CopiesAnOverlappingRangeSeparately()
    {
        var build = Table(18, (1, [(0, 12), (6, 12)]));

        var compact = BuildEditing.Compact(build);

        Assert.Equal(24, compact.Vertices.Count);
        Assert.Equal(12u, compact.Symbols[0].Frames[1].VertexStart);
        Assert.Equal(Range(build, build.Symbols[0].Frames[1]), Range(compact, compact.Symbols[0].Frames[1]));
    }

    [Fact]
    public void PlacesAnEmptyFrameAtTheCurrentEnd_AndKeepsItEmpty()
    {
        var build = Table(12, (1, [(0, 6), (0, 0), (6, 6)]));

        var frames = BuildEditing.Compact(build).Symbols[0].Frames;

        Assert.Equal([(0u, 6u), (6u, 0u), (6u, 6u)], frames.Select(f => (f.VertexStart, f.VertexCount)));
    }

    [Fact]
    public void ReturnsACopy_AndLeavesTheInputAlone()
    {
        var build = Table(18, (1, [(6, 6)]));
        byte[] before = BuildBinary.Write(build);

        var compact = BuildEditing.Compact(build);
        compact.Symbols[0].Frames[0].X = 99;

        Assert.NotSame(build, compact);
        Assert.NotSame(build.Symbols[0], compact.Symbols[0]);
        Assert.Equal(before, BuildBinary.Write(build));
    }

    [Fact]
    public void KeepsTheHeaderAndTheNameTable_IncludingAnAbsentOne()
    {
        var build = Table(6, (1, [(0, 6)]));
        build.Version = 6;
        build.Names.Add("arm");
        build.Names.Add("head");

        var compact = BuildEditing.Compact(build);

        Assert.Equal(("compact", 6u), (compact.Name, compact.Version));
        Assert.Equal(build.AtlasNames, compact.AtlasNames);
        Assert.True(compact.Names.Present);
        Assert.Equal(build.Names.Entries, compact.Names.Entries);

        var bare = Table(6, (1, [(0, 6)]));
        bare.Names.Present = false;
        Assert.False(BuildEditing.Compact(bare).Names.Present);
    }

    [Fact]
    public void RoundTripsThroughTheBinaryFormat()
    {
        var compact = BuildEditing.Compact(Table(60, (7, [(30, 6), (6, 12)]), (3, [(48, 6)])));

        var read = BuildBinary.Read(BuildBinary.Write(compact));

        Assert.Equal(compact.Vertices, read.Vertices);
        Assert.Equal(
            compact.Symbols.SelectMany(s => s.Frames).Select(f => (f.VertexStart, f.VertexCount)),
            read.Symbols.SelectMany(s => s.Frames).Select(f => (f.VertexStart, f.VertexCount))
        );
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public void RefusesARangePastTheTable()
    {
        var build = Table(12, (1, [(10, 6)]));

        Assert.Throws<ArgumentException>(() => BuildEditing.Compact(build));
    }
}

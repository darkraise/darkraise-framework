namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Imaging.Formats;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlExportKit;

public sealed class ScmlExportWriteTests
{
    private static (ScmlExportKit Kit, ScmlExportPlan Plan) Fixture()
    {
        var kit = new ScmlExportKit();
        var plan = kit.Plan([
            Variant(
                "idle",
                AnimFacing.Down,
                30,
                Frame(El("arm", "front", 0), El("ghost", "back", 0), El("wing", "mid", 0), El("flat", "flat", 0))
            ),
        ]);
        return (kit, plan);
    }

    [Fact]
    public void Write_PutsTheProjectTheRecordAndStraightAlphaImagesInTheSink()
    {
        var (_, plan) = Fixture();
        var sink = new MemoryExportSink();

        var result = ScmlExport.Write(plan, sink, CancellationToken.None);

        Assert.Equal(plan.Images.Count, result.Images);
        Assert.Equal(plan.Losses, result.Losses);
        string[] expected =
        [
            .. plan
                .Images.Select(i => i.RelativePath)
                .Append("herta.scml")
                .Append("herta.darkraise.json")
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(expected, sink.Files.Keys.Order(StringComparer.Ordinal).ToArray());

        var read = ScmlReader.Read(new MemoryStream(sink.Files["herta.scml"]), "herta.scml");
        using var again = new MemoryStream();
        ScmlWriter.Write(again, read);
        Assert.Equal(sink.Files["herta.scml"], again.ToArray());
        var record = ScmlRecord.TryRead(new MemoryStream(sink.Files["herta.darkraise.json"]), out _);
        Assert.NotNull(record);
        Assert.Equal(new ScmlRecordMatch(1, 1), record!.Match(read));

        var arm = PngImage.DecodeRgba8(sink.Files["arm/arm-0.png"]);
        Assert.Equal((16, 16), (arm.Width, arm.Height));
        Assert.Equal(BuildEditKit.Pattern(16, 16, 1), arm.Rgba);
        var wing = PngImage.DecodeRgba8(sink.Files["wing/wing-0.png"]);
        Assert.Equal((8, 8), (wing.Width, wing.Height));
        Assert.Equal(BuildEditKit.Pattern(8, 8, 6), wing.Rgba);
        var ghost = PngImage.DecodeRgba8(sink.Files["ghost/ghost-0.png"]);
        Assert.Equal(8, ghost.Width);
        Assert.InRange((int)ghost.Rgba[0], 197, 201);
        Assert.InRange((int)ghost.Rgba[1], 98, 102);
        Assert.InRange((int)ghost.Rgba[2], 48, 52);
        Assert.Equal(128, ghost.Rgba[3]);
    }

    [Fact]
    public void Write_GivesAFrameWithNoSizeATransparentOnePixelImage()
    {
        var (_, plan) = Fixture();
        var sink = new MemoryExportSink();

        ScmlExport.Write(plan, sink, CancellationToken.None);

        var flat = PngImage.DecodeRgba8(sink.Files["flat/flat-0.png"]);
        Assert.Equal((1, 1, (byte)0), (flat.Width, flat.Height, flat.Rgba[3]));
    }

    [Fact]
    public void Write_FillsFrameNumberGapsWithCopiesAndTransparentPadding()
    {
        var kit = new ScmlExportKit();
        var plan = kit.Plan([Variant("idle", AnimFacing.Down, 40, Frame(El("slab", "front", 5)))]);
        var sink = new MemoryExportSink();

        ScmlExport.Write(plan, sink, CancellationToken.None);

        Assert.Equal(sink.Files["slab/slab-0.png"], sink.Files["slab/slab-1.png"]);
        Assert.Equal(sink.Files["slab/slab-0.png"], sink.Files["slab/slab-2.png"]);
        foreach (string gap in new[] { "slab/slab-3.png", "slab/slab-4.png" })
        {
            var png = PngImage.DecodeRgba8(sink.Files[gap]);
            Assert.Equal((1, 1, (byte)0), (png.Width, png.Height, png.Rgba[3]));
        }
        Assert.Equal(BuildEditKit.Pattern(8, 8, 5), PngImage.DecodeRgba8(sink.Files["slab/slab-5.png"]).Rgba);
    }

    [Fact]
    public void Write_RecordsThePixelHashOfEveryImageItWrites()
    {
        var kit = new ScmlExportKit();
        var plan = kit.Plan([Variant("idle", AnimFacing.Down, 40, Frame(El("slab", "front", 5), El("flat", "flat", 0)))]);
        var sink = new MemoryExportSink();

        ScmlExport.Write(plan, sink, CancellationToken.None);

        var record = ScmlRecord.TryRead(new MemoryStream(sink.Files["herta.darkraise.json"]), out _)!;
        Assert.Equal(
            plan.Images.Select(i => i.RelativePath).Order(StringComparer.Ordinal),
            record.FrameHashes.Keys.Order(StringComparer.Ordinal)
        );
        foreach (var image in plan.Images)
        {
            var png = PngImage.DecodeRgba8(sink.Files[image.RelativePath]);
            Assert.Equal(StraightHash(png.Width, png.Height, png.Rgba), record.FrameHashes[image.RelativePath]);
        }
        Assert.Equal(record.FrameHashes["slab/slab-0.png"], record.FrameHashes["slab/slab-1.png"]);
        Assert.NotEqual(record.FrameHashes["slab/slab-0.png"], record.FrameHashes["slab/slab-5.png"]);
    }

    private static string StraightHash(int width, int height, byte[] straightRgba)
    {
        var bytes = new byte[8 + straightRgba.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), height);
        straightRgba.CopyTo(bytes, 8);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    [Fact]
    public void Write_RefusesAFrameWhosePixelsCannotBeExtracted_NamingTheSymbolAndFrame()
    {
        var kit = new ScmlExportKit();
        var variants = new[] { Variant("idle", AnimFacing.Down, 40, Frame(El("arm", "front", 1))) };
        var scene = new AnimExportScene(
            MapSource.Of(kit.Build, new PageSet([]), "fx"),
            new HashSet<uint>(),
            new HashSet<uint>(),
            null,
            h => h == KleiHash.Of("arm") ? "arm" : null
        );
        var plan = ScmlExport.Plan(scene, kit.Build, variants, kit.Source(variants), "herta");

        var ex = Assert.Throws<InvalidDataException>(() =>
            ScmlExport.Write(plan, new MemoryExportSink(), CancellationToken.None)
        );

        Assert.Contains("arm", ex.Message, StringComparison.Ordinal);
        Assert.Contains("frame 0", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_RefusesAnImageWhoseSymbolDoesNotResolve()
    {
        var kit = new ScmlExportKit();
        var variants = new[] { Variant("idle", AnimFacing.Down, 40, Frame(El("arm", "front", 0))) };
        var plan = kit.Plan(variants);
        var unresolved = plan with
        {
            Images = [new ScmlExportImage("mystery/mystery-0.png", KleiHash.Of("mystery"), 0)],
        };

        var ex = Assert.Throws<InvalidDataException>(() =>
            ScmlExport.Write(unresolved, new MemoryExportSink(), CancellationToken.None)
        );

        Assert.Contains("0x", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_StopsWhenCancelled()
    {
        var (_, plan) = Fixture();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => ScmlExport.Write(plan, new MemoryExportSink(), cts.Token));
    }
}

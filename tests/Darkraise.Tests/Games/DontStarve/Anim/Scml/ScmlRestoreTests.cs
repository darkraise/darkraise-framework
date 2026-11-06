namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlImportKit;

public sealed class ScmlRestoreTests
{
    private static ScmlProject Sample() =>
        Single(
            Clip(
                0,
                "walk",
                101,
                false,
                [
                    MKey(0, 0, Ref(0, 0, 0, 1), Ref(1, 1, 0, 0)),
                    MKey(1, 34, Ref(0, 0, 1, 1), Ref(1, 1, 1, 0)),
                    MKey(2, 67, Ref(0, 0, 2, 1)),
                ],
                Line(
                    0,
                    "limb",
                    TKey(0, 0, Obj(0, 0, 7, -3, 0, 2, 3)),
                    TKey(1, 34, Obj(0, 0, 8, -3, 0, 2, 3)),
                    TKey(2, 67, Obj(0, 0, 9, -3, 0, 2, 3))
                ),
                Line(1, "head", TKey(0, 0, Obj(1, 0, 1, 1)), TKey(1, 34, Obj(1, 0, 2, 1)))
            ),
            Clip(1, "run", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "body", TKey(0, 0, Obj(0, 1))))
        );

    private static ScmlRecord RecordFor(ScmlProject original)
    {
        var entity = original.Entities[0];
        var record = new ScmlRecord { BuildName = "wilson" };
        record.Symbols.Add(
            new ScmlRecordSymbol
            {
                Hash = KleiHash.Of("a"),
                Name = "a",
                Frames = [new ScmlRecordSymbolFrame { Number = 0, Duration = 3 }],
            }
        );
        var e = new ScmlRecordEntity { Id = 0, Name = "ent" };
        e.Animations.Add(
            new ScmlRecordAnimation
            {
                Id = 0,
                Name = "walk_cycle",
                Facing = (byte)(AnimFacing.Left | AnimFacing.Right),
                BankHash = KleiHash.Of("recorded_bank"),
                BankName = "recorded_bank",
                FrameRate = 30,
                Fingerprint = ScmlRecord.Fingerprint(original, entity, entity.Animations[0]),
                Timelines =
                [
                    new ScmlRecordTimeline
                    {
                        Id = 0,
                        LayerHash = KleiHash.Of("limb"),
                        LayerName = "limb",
                        SymbolHash = KleiHash.Of("a"),
                        SymbolName = "a",
                    },
                    new ScmlRecordTimeline
                    {
                        Id = 1,
                        LayerHash = 0xDEADBEEF,
                        SymbolHash = 0xCAFEF00D,
                    },
                ],
                Frames =
                [
                    new ScmlRecordFrame
                    {
                        X = -10,
                        Y = -20,
                        Width = 30,
                        Height = 40,
                        Events = [11, 12],
                    },
                    new ScmlRecordFrame
                    {
                        X = 1,
                        Y = 2,
                        Width = 3,
                        Height = 4,
                    },
                    new ScmlRecordFrame
                    {
                        X = 5,
                        Y = 6,
                        Width = 7,
                        Height = 8,
                        Events = [13],
                    },
                ],
            }
        );
        e.Animations.Add(
            new ScmlRecordAnimation
            {
                Id = 1,
                Name = "run",
                Facing = 255,
                BankHash = KleiHash.Of("recorded_bank"),
                FrameRate = 30,
                Fingerprint = ScmlRecord.Fingerprint(original, entity, entity.Animations[1]),
                Timelines =
                [
                    new ScmlRecordTimeline
                    {
                        Id = 0,
                        LayerHash = KleiHash.Of("body"),
                        LayerName = "body",
                        SymbolHash = KleiHash.Of("a"),
                    },
                ],
                Frames = [new ScmlRecordFrame()],
            }
        );
        record.Entities.Add(e);
        return record;
    }

    private static void Near(double expected, double actual) =>
        Assert.True(Math.Abs(expected - actual) < 1e-4, $"expected {expected}, got {actual}");

    [Fact]
    public void Bake_RestoresMatchingAnimationsAndCompilesTheEditedOneLikeKlei()
    {
        var original = Sample();
        var record = RecordFor(original);
        // A key added to "run" after the export: its fingerprint no longer matches.
        var edited = ScmlRecordTests.EditAnimAt(
            original,
            1,
            a =>
                a with
                {
                    Mainline = [.. a.Mainline, MKey(1, 50, Ref(0, 0, 1))],
                    Timelines = [a.Timelines[0] with { Keys = [.. a.Timelines[0].Keys, TKey(1, 50, Obj(0, 1, 4))] }],
                }
        );

        var result = ScmlBaker.Bake(edited, "herta", record, CancellationToken.None);

        var walk = result.Anim.Animations[0];
        Assert.Equal(
            ("walk_cycle", AnimFacing.Left | AnimFacing.Right, KleiHash.Of("recorded_bank"), 30f),
            (walk.Name, walk.Facing, walk.BankHash, walk.FrameRate)
        );
        Assert.Equal(3, walk.Frames.Count);
        Assert.Equal(new uint[] { 11, 12 }, walk.Frames[0].Events.ToArray());
        Assert.Empty(walk.Frames[1].Events);
        Assert.Equal((-10f, -20f, 30f, 40f), (walk.Frames[0].X, walk.Frames[0].Y, walk.Frames[0].Width, walk.Frames[0].Height));
        Assert.Equal((5f, 6f, 7f, 8f), (walk.Frames[2].X, walk.Frames[2].Y, walk.Frames[2].Width, walk.Frames[2].Height));

        Assert.Equal(new[] { 2, 2, 1 }, walk.Frames.Select(f => f.Elements.Count).ToArray());
        var limb = walk.Frames[0].Elements[0];
        Assert.Equal((KleiHash.Of("a"), 0u, KleiHash.Of("limb")), (limb.SymbolHash, limb.SymbolFrame, limb.LayerHash));
        Near(2, limb.A);
        Near(0, limb.B);
        Near(0, limb.C);
        Near(3, limb.D);
        Near(7, limb.Tx);
        Near(3, limb.Ty);
        Near(8, walk.Frames[1].Elements[0].Tx);
        Near(9, walk.Frames[2].Elements[0].Tx);
        var head = walk.Frames[0].Elements[1];
        Assert.Equal((0xCAFEF00Du, 0u, 0xDEADBEEFu), (head.SymbolHash, head.SymbolFrame, head.LayerHash));
        Near(-5, limb.Z);
        Near(0, head.Z);

        var run = result.Anim.Animations[1];
        Assert.Equal(("run", (AnimFacing)255, 40f), (run.Name, run.Facing, run.FrameRate));
        Assert.Equal(4, run.Frames.Count);

        Assert.Equal(new ScmlRestoreSummary(1, 2), result.Restore);
        Assert.Contains(
            "1 of 2 animations restored; 1 changed in Spriter since the export and compile like Klei's compiler.",
            result.Warnings
        );
        Assert.Equal(3u, result.Symbols.Single(s => s.Name == "a").Frames.Single(f => f.FrameNumber == 0).Duration);
        Assert.All(result.Symbols.Single(s => s.Name == "b").Frames, f => Assert.Equal(1u, f.Duration));
    }

    [Fact]
    public void Bake_RestoresEverythingWhenNothingChanged()
    {
        var original = Sample();

        var result = ScmlBaker.Bake(original, "herta", RecordFor(original), CancellationToken.None);

        Assert.Equal(new ScmlRestoreSummary(2, 2), result.Restore);
        Assert.Equal("2 of 2 animations restored.", result.Restore!.Text);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("changed in Spriter"));
    }

    public static TheoryData<string, string> InvalidEntries =>
        new()
        {
            { "rate0", "frame rate 0" },
            { "rateNaN", "frame rate NaN" },
            { "rateNegative", "frame rate -30" },
            { "name", "non-ASCII name" },
            { "layer", "non-ASCII name" },
            { "nullFrame", "a missing frame" },
            { "nullEvents", "a missing frame" },
            { "events", "more than 1,024 events" },
        };

    [Theory]
    [MemberData(nameof(InvalidEntries))]
    public void Bake_CompilesAnInvalidMatchedEntryLikeKlei_WithAWarning(string fault, string reason)
    {
        var original = Sample();
        var record = RecordFor(original);
        var entry = record.Entities[0].Animations[0];
        switch (fault)
        {
            case "rate0":
                entry.FrameRate = 0;
                break;
            case "rateNaN":
                entry.FrameRate = float.NaN;
                break;
            case "rateNegative":
                entry.FrameRate = -30;
                break;
            case "name":
                entry.Name = "walk_é";
                break;
            case "layer":
                entry.Timelines[0].LayerName = "слой";
                break;
            case "nullFrame":
                entry.Frames[1] = null!;
                break;
            case "nullEvents":
                entry.Frames[0].Events = null!;
                break;
            case "events":
                entry.Frames[0].Events = [.. Enumerable.Range(0, 1025).Select(i => (uint)i)];
                break;
        }

        var result = ScmlBaker.Bake(original, "herta", record, CancellationToken.None);

        Assert.Equal(new ScmlRestoreSummary(1, 2), result.Restore);
        Assert.Equal("walk", result.Anim.Animations[0].Name);
        Assert.Contains(result.Warnings, w => w == $"The record entry for walk has {reason}; it compiles like Klei's compiler.");
    }

    [Fact]
    public void TryRead_RefusesARecordLargerThanTheLimit()
    {
        var big = new MemoryStream();
        big.Write("{\"Version\":1,\"BuildName\":\""u8);
        big.Write(new byte[ScmlRecord.MaxBytes]);
        big.Position = 0;

        var record = ScmlRecord.TryRead(big, out string? warning);

        Assert.Null(record);
        Assert.Equal("could not be read: it is larger than 64 MiB. Restore mode is unavailable.", warning);
    }

    [Fact]
    public void Compile_WithARestoredAnimationTakesTheRecordedBuildName()
    {
        var original = Sample();
        var record = RecordFor(original);
        var images = ImagesFor(original);

        Assert.Equal("wilson", Compile(original, images, restore: record).Build.Name);

        var nothingMatches = ScmlRecordTests.EditAnimAt(
            ScmlRecordTests.EditAnimAt(original, 0, a => a with { Length = 102 }),
            1,
            a => a with { Length = 102 }
        );
        Assert.Equal("herta", Compile(nothingMatches, images, restore: record).Build.Name);
        Assert.Equal("herta", Compile(original, images).Build.Name);
    }
}

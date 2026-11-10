namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using static Darkraise.Tests.Games.DontStarve.Anim.AnimEditingKit;

public class AnimEditingVariantTests
{
    private const AnimFacing Side = AnimFacing.Left | AnimFacing.Right;

    private sealed class Fix
    {
        public AnimFile Doc { get; } = new();
        public Animation IdleSide { get; }
        public Animation IdleUp { get; }
        public Animation Run { get; }
        public Animation OtherBank { get; }

        public Fix()
        {
            Doc.Names.Add("arm");
            IdleSide = Add(Doc, "idle_loop", "wilson", Side, Frame(1, El("arm")), Frame(2, El("arm", tx: 5)));
            IdleUp = Add(Doc, "idle_loop", "wilson", AnimFacing.Up, Frame(3, El("arm")));
            Run = Add(Doc, "run_loop", "wilson", All, Frame(4, El("arm")));
            OtherBank = Add(Doc, "idle_loop", "wendy", All, Frame(5, El("arm")));
            IdleSide.FrameRate = 12;
            Run.FrameRate = 24;
            IdleSide.Frames[0].Events.Add(KleiHash.Of("step"));
        }

        public AnimGroupKey IdleRow => AnimEditing.KeyOf(IdleSide);
    }

    // --- keys and facing sets ---

    [Fact]
    public void KeyOf_GroupsByBankAndAsciiCaseInsensitiveName()
    {
        var fix = new Fix();
        var upper = Add(fix.Doc, "IDLE_Loop", "wilson", AnimFacing.Down, Frame(0));
        var e1 = Add(fix.Doc, "É", "wilson", All, Frame(0));
        var e2 = Add(fix.Doc, "é", "wilson", All, Frame(0));

        Assert.Equal(AnimEditing.KeyOf(fix.IdleSide), AnimEditing.KeyOf(upper));
        Assert.NotEqual(AnimEditing.KeyOf(fix.IdleSide), AnimEditing.KeyOf(fix.OtherBank));
        Assert.Equal(new AnimGroupKey(KleiHash.Of("wilson"), "idle_loop"), AnimEditing.KeyOf(upper));
        Assert.NotEqual(AnimEditing.KeyOf(e1), AnimEditing.KeyOf(e2));
    }

    [Fact]
    public void FacingSets_AreKleisSets_InTheSpecsOrder()
    {
        const AnimFacing right = AnimFacing.Right,
            up = AnimFacing.Up,
            left = AnimFacing.Left,
            down = AnimFacing.Down,
            upRight = AnimFacing.UpRight,
            upLeft = AnimFacing.UpLeft,
            downRight = AnimFacing.DownRight,
            downLeft = AnimFacing.DownLeft;
        var expected = new (string, AnimFacing)[]
        {
            ("All", All),
            ("Up", up),
            ("Down", down),
            ("Side", left | right),
            ("Left", left),
            ("Right", right),
            ("Up side", upLeft | upRight),
            ("Down side", downLeft | downRight),
            ("Up left", upLeft),
            ("Up right", upRight),
            ("Down left", downLeft),
            ("Down right", downRight),
            ("Diagonals", upRight | upLeft | downRight | downLeft),
            ("Cardinals", right | up | left | down),
        };

        Assert.Equal(expected, AnimEditing.FacingSets.ToArray());
    }

    // --- new, duplicate, rename, delete ---

    [Fact]
    public void NewVariant_AppendsOneEmptyFrame_OnAnExistingBank_WithoutANewTableEntry()
    {
        var fix = new Fix();
        int names = fix.Doc.Names.Entries.Count;

        Assert.Null(AnimEditing.NewVariant(fix.Doc, "  idle_new ", "wilson", AnimFacing.Down, 24, null, out var created));

        Assert.Same(created, fix.Doc.Animations[^1]);
        Assert.Equal(
            ("idle_new", AnimFacing.Down, KleiHash.Of("wilson"), 24f),
            (created.Name, created.Facing, created.BankHash, created.FrameRate)
        );
        var frame = Assert.Single(created.Frames);
        Assert.Empty(frame.Elements);
        Assert.Empty(frame.Events);
        Assert.Equal((0f, 0f, 0f, 0f), Box(frame));
        Assert.Equal(names, fix.Doc.Names.Entries.Count);
    }

    [Fact]
    public void NewVariant_OnANewBank_AppendsTheBankName()
    {
        var fix = new Fix();

        Assert.Null(AnimEditing.NewVariant(fix.Doc, "idle_loop", "willow", All, 30, null, out var created));

        Assert.Equal(KleiHash.Of("willow"), created.BankHash);
        Assert.Equal("willow", Names(fix.Doc)[^1]);
    }

    [Fact]
    public void NewVariant_CopyOf_DeepCopiesTheFrames_AndWritesKleiZ()
    {
        var fix = new Fix();

        Assert.Null(
            AnimEditing.NewVariant(fix.Doc, "idle_side_copy", "wilson", AnimFacing.Down, 12, fix.IdleSide, out var created)
        );

        Assert.Equal(2, created.Frames.Count);
        for (int i = 0; i < 2; i++)
        {
            var source = fix.IdleSide.Frames[i];
            var copy = created.Frames[i];
            Assert.NotSame(source, copy);
            Assert.Equal(source.Elements.Select(e => e with { Z = 0 }), copy.Elements.Select(e => e with { Z = 0 }));
            Assert.Equal(source.Events, copy.Events);
            Assert.Equal(Box(source), Box(copy));
            Assert.Equal(new[] { -5f }, Zs(copy));
            Assert.Equal(new[] { StoredZ }, Zs(source));
        }
    }

    [Theory]
    [InlineData("", "wilson", 8, 30f, "Enter an animation name.")]
    [InlineData("   ", "wilson", 8, 30f, "Enter an animation name.")]
    [InlineData("x", "  ", 8, 30f, "Enter a bank name.")]
    [InlineData("x", "wilson", 8, 0f, "Frame rate must be between 1 and 120.")]
    [InlineData("x", "wilson", 8, 121f, "Frame rate must be between 1 and 120.")]
    [InlineData("x", "wilson", 8, float.NaN, "Frame rate must be between 1 and 120.")]
    [InlineData("IDLE_LOOP", "wilson", 1, 30f, "IDLE_LOOP already has a variant facing Right in bank wilson.")]
    [InlineData("idle_loop", "wilson", 255, 30f, "idle_loop already has a variant facing Right in bank wilson.")]
    [InlineData("idle_loop", "wendy", 64, 30f, "idle_loop already has a variant facing Down right in bank wendy.")]
    public void NewVariant_Refuses_AndChangesNothing(string name, string bank, int facing, float rate, string reason)
    {
        var fix = new Fix();
        byte[] before = Bytes(fix.Doc);

        Assert.Equal(reason, AnimEditing.NewVariant(fix.Doc, name, bank, (AnimFacing)facing, rate, null, out var created));

        Assert.Null(created);
        Assert.Equal(before, Bytes(fix.Doc));
    }

    [Fact]
    public void NewVariant_RefusesABankNameWhoseHashCollides_AndAllowsADisjointFacingOrAnotherBank()
    {
        var fix = new Fix();
        fix.Doc.Names.Add(CollideA);
        byte[] before = Bytes(fix.Doc);

        Assert.Equal(
            $"{CollideB} has the same hash as {CollideA}; choose another name.",
            AnimEditing.NewVariant(fix.Doc, "x", CollideB, All, 30, null, out _)
        );
        Assert.Equal(before, Bytes(fix.Doc));

        Assert.Null(AnimEditing.NewVariant(fix.Doc, "idle_loop", "wilson", AnimFacing.Down, 30, null, out _));
        Assert.Null(AnimEditing.NewVariant(fix.Doc, "run_loop", "wendy", All, 30, null, out _));
    }

    [Fact]
    public void DuplicateRow_CopiesEveryVariantOfTheRow_AsNameCopyThenCopy2()
    {
        var fix = new Fix();
        var wendyCopy = Add(fix.Doc, "idle_loop_copy", "wendy", All, Frame(0));

        Assert.Null(AnimEditing.DuplicateRow(fix.Doc, fix.IdleRow, out var first));

        Assert.Equal(new[] { "idle_loop_copy", "idle_loop_copy" }, first.Select(a => a.Name));
        Assert.Equal(new[] { Side, AnimFacing.Up }, first.Select(a => a.Facing));
        Assert.Equal(new[] { 12f, 30f }, first.Select(a => a.FrameRate));
        Assert.All(first, a => Assert.Equal(KleiHash.Of("wilson"), a.BankHash));
        Assert.Equal(first, fix.Doc.Animations.TakeLast(2));
        Assert.NotSame(fix.IdleSide.Frames[0], first[0].Frames[0]);
        Assert.Equal(fix.IdleSide.Frames[0].Events, first[0].Frames[0].Events);
        Assert.Equal(new[] { -5f }, Zs(first[0].Frames[0]));

        Assert.Null(AnimEditing.DuplicateRow(fix.Doc, fix.IdleRow, out var second));
        Assert.Equal(new[] { "idle_loop_copy2", "idle_loop_copy2" }, second.Select(a => a.Name));
        Assert.Same(wendyCopy, fix.Doc.Animations[4]);
    }

    [Fact]
    public void RenameRow_RenamesEveryVariantOfTheRow_AndAllowsACaseOnlyChange()
    {
        var fix = new Fix();

        Assert.Null(AnimEditing.RenameRow(fix.Doc, fix.IdleRow, "  walk "));

        Assert.Equal(new[] { "walk", "walk", "run_loop", "idle_loop" }, fix.Doc.Animations.Select(a => a.Name));

        Assert.Null(AnimEditing.RenameRow(fix.Doc, AnimEditing.KeyOf(fix.IdleSide), "WALK"));
        Assert.Equal(new[] { "WALK", "WALK" }, new[] { fix.IdleSide.Name, fix.IdleUp.Name });
    }

    [Theory]
    [InlineData("", "Enter an animation name.")]
    [InlineData("run_loop", "run_loop already has a variant facing Right in bank wilson.")]
    public void RenameRow_Refuses_AndChangesNothing(string newName, string reason)
    {
        var fix = new Fix();
        byte[] before = Bytes(fix.Doc);

        Assert.Equal(reason, AnimEditing.RenameRow(fix.Doc, fix.IdleRow, newName));

        Assert.Equal(before, Bytes(fix.Doc));
    }

    [Fact]
    public void DeleteRow_RemovesEveryVariantOfTheRow_AndTheLastRowLeavesAnAnimFileThatReadsBack()
    {
        var fix = new Fix();

        Assert.Null(AnimEditing.DeleteRow(fix.Doc, fix.IdleRow));
        Assert.Equal(new[] { fix.Run, fix.OtherBank }, fix.Doc.Animations);

        Assert.Null(AnimEditing.DeleteRow(fix.Doc, AnimEditing.KeyOf(fix.Run)));
        Assert.Null(AnimEditing.DeleteRow(fix.Doc, AnimEditing.KeyOf(fix.OtherBank)));
        Assert.Empty(AnimBinary.Read(Bytes(fix.Doc)).Animations);
    }

    [Fact]
    public void DeleteVariant_RemovesOnlyThatVariant()
    {
        var fix = new Fix();

        Assert.Null(AnimEditing.DeleteVariant(fix.Doc, fix.IdleUp));

        Assert.Equal(new[] { fix.IdleSide, fix.Run, fix.OtherBank }, fix.Doc.Animations);
    }

    // --- facing ---

    [Fact]
    public void SetFacing_ChangesTheFacing_WhenNoOtherVariantOfTheRowSharesABit()
    {
        var fix = new Fix();

        Assert.Null(AnimEditing.SetFacing(fix.Doc, fix.IdleUp, AnimFacing.Down));
        Assert.Equal(AnimFacing.Down, fix.IdleUp.Facing);

        Assert.Null(AnimEditing.SetFacing(fix.Doc, fix.IdleUp, AnimFacing.Down));
    }

    [Fact]
    public void SetFacing_RefusesAnOverlap_AndChangesNothing()
    {
        var fix = new Fix();
        byte[] before = Bytes(fix.Doc);

        Assert.Equal(
            "idle_loop already has a variant facing Right in bank wilson.",
            AnimEditing.SetFacing(fix.Doc, fix.IdleUp, Side)
        );

        Assert.Equal(before, Bytes(fix.Doc));
    }

    [Fact]
    public void AddFacingVariant_AppendsACopyWithTheNewFacing_AndRefusesAnOverlap()
    {
        var fix = new Fix();

        Assert.Null(AnimEditing.AddFacingVariant(fix.Doc, fix.IdleUp, AnimFacing.Down, out var created));

        Assert.Same(created, fix.Doc.Animations[^1]);
        Assert.Equal(
            ("idle_loop", AnimFacing.Down, KleiHash.Of("wilson"), 30f),
            (created.Name, created.Facing, created.BankHash, created.FrameRate)
        );
        Assert.NotSame(fix.IdleUp.Frames[0], created.Frames[0]);
        Assert.Equal(AnimFacing.Up, fix.IdleUp.Facing);

        byte[] before = Bytes(fix.Doc);
        Assert.Equal(
            "idle_loop already has a variant facing Right in bank wilson.",
            AnimEditing.AddFacingVariant(fix.Doc, fix.IdleUp, AnimFacing.Right, out var refused)
        );
        Assert.Null(refused);
        Assert.Equal(before, Bytes(fix.Doc));
    }

    // --- banks ---

    [Fact]
    public void RenameBank_RewritesEveryVariantOfTheBank_AppendsTheNewName_AndDropsTheUnusedOldOne()
    {
        var fix = new Fix();
        uint willow = KleiHash.Of("willow");

        Assert.Null(AnimEditing.RenameBank(fix.Doc, KleiHash.Of("wilson"), "willow"));

        Assert.Equal(new[] { willow, willow, willow, KleiHash.Of("wendy") }, fix.Doc.Animations.Select(a => a.BankHash));
        Assert.Equal(new[] { "arm", "wendy", "willow" }, Names(fix.Doc));
    }

    [Fact]
    public void RenameBank_KeepsTheOldNameWhileAnEventStillUsesItsHash()
    {
        var fix = new Fix();
        fix.IdleSide.Frames[0].Events.Add(KleiHash.Of("wilson"));

        Assert.Null(AnimEditing.RenameBank(fix.Doc, KleiHash.Of("wilson"), "willow"));

        Assert.Equal(new[] { "arm", "wilson", "wendy", "willow" }, Names(fix.Doc));
    }

    [Fact]
    public void RenameBank_ToACaseVariant_KeepsTheHashAndReplacesTheStoredSpelling()
    {
        var fix = new Fix();

        Assert.Null(AnimEditing.RenameBank(fix.Doc, KleiHash.Of("wilson"), "Wilson"));

        Assert.Equal(KleiHash.Of("wilson"), fix.IdleSide.BankHash);
        Assert.Equal(new[] { "arm", "wendy", "Wilson" }, Names(fix.Doc));
    }

    [Fact]
    public void RenameBank_Refuses_AndChangesNothing()
    {
        var fix = new Fix();
        fix.Doc.Names.Add(CollideA);
        byte[] before = Bytes(fix.Doc);
        uint wilson = KleiHash.Of("wilson");

        Assert.Equal("Enter a bank name.", AnimEditing.RenameBank(fix.Doc, wilson, "  "));
        Assert.Equal(
            $"{CollideB} has the same hash as {CollideA}; choose another name.",
            AnimEditing.RenameBank(fix.Doc, wilson, CollideB)
        );
        Assert.Equal(
            "idle_loop already has a variant facing Right in bank wendy.",
            AnimEditing.RenameBank(fix.Doc, wilson, "wendy")
        );
        Assert.Equal(before, Bytes(fix.Doc));
        Assert.Throws<ArgumentException>(() => AnimEditing.RenameBank(fix.Doc, KleiHash.Of("nobody"), "x"));
    }

    // --- symbols ---

    [Fact]
    public void RenameSymbol_RepointsEveryElementOfTheSymbol_LeavesLayersAlone_AndSwapsTheTableEntry()
    {
        var doc = new AnimFile();
        doc.Names.Add("arm");
        doc.Names.Add("arm_layer");
        doc.Names.Add("head");
        var v = Add(
            doc,
            "idle",
            "rig",
            All,
            Frame(1, El("arm", layer: "arm_layer"), El("head")),
            Frame(2, El("arm", layer: "arm_layer"), El("arm", tx: 3, layer: "arm_layer"))
        );
        var head = v.Frames[0].Elements[1];

        int changed = AnimEditing.RenameSymbol(doc, KleiHash.Of("arm"), "hand");

        Assert.Equal(3, changed);
        Assert.Equal(
            new[] { KleiHash.Of("hand"), KleiHash.Of("hand"), KleiHash.Of("hand") },
            new[] { v.Frames[0].Elements[0], v.Frames[1].Elements[0], v.Frames[1].Elements[1] }.Select(e => e.SymbolHash)
        );
        Assert.All(
            new[] { v.Frames[0].Elements[0], v.Frames[1].Elements[0], v.Frames[1].Elements[1] },
            e => Assert.Equal(KleiHash.Of("arm_layer"), e.LayerHash)
        );
        Assert.Equal(head, v.Frames[0].Elements[1]);
        Assert.Equal(StoredZ, v.Frames[1].Elements[1].Z);
        Assert.Equal(new[] { "arm_layer", "head", "rig", "hand" }, Names(doc));
    }

    [Fact]
    public void RenameSymbol_KeepsTheOldNameWhileALayerStillUsesIt()
    {
        var doc = new AnimFile();
        doc.Names.Add("arm");
        Add(doc, "idle", "rig", All, Frame(1, El("arm")));

        Assert.Equal(1, AnimEditing.RenameSymbol(doc, KleiHash.Of("arm"), "hand"));

        Assert.Equal(new[] { "arm", "rig", "hand" }, Names(doc));
    }

    // --- overlap notes ---

    [Fact]
    public void OverlapNotes_AreParallelToTheAnimations_AndNameEveryVariantThatSharesAFacing()
    {
        var fix = new Fix();
        Assert.All(AnimEditing.OverlapNotes(fix.Doc), n => Assert.Equal("", n));
        Assert.Equal(4, AnimEditing.OverlapNotes(fix.Doc).Count);

        Add(fix.Doc, "IDLE_LOOP", "wilson", AnimFacing.Right, Frame(9));

        var notes = AnimEditing.OverlapNotes(fix.Doc);

        const string note = "Another variant of this animation shares a facing; the game plays the first one.";
        Assert.Equal(new[] { note, "", "", "", note }, notes);
        Assert.Null(AnimEditing.SetFrameRate(fix.Run, 60));
    }
}

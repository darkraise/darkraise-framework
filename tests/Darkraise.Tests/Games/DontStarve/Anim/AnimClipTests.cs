namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Text.Json;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;

public sealed class AnimClipTests
{
    private const string Valid = "{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"elements\",\"names\":{},\"elements\":[]}";
    private static readonly AnimFacing Side = AnimFacing.Right | AnimFacing.Left;

    private static uint H(string s) => KleiHash.Of(s);

    private static AnimElement El(string symbol, float tx, float z = 0.5f) =>
        new(H(symbol), 3, H(symbol + "_layer"), 1, 0, 0, 1, tx, 0, z);

    private static Animation Variant(AnimFile f, string name, AnimFacing facing, string bank, params AnimElement[][] frames)
    {
        var v = new Animation
        {
            Name = name,
            Facing = facing,
            BankHash = H(bank),
            FrameRate = 30,
        };
        f.Names.Add(bank);
        foreach (var elements in frames)
        {
            var frame = new AnimFrame
            {
                X = 0,
                Y = 0,
                Width = 10,
                Height = 10,
            };
            frame.Elements.AddRange(elements);
            v.Frames.Add(frame);
        }
        f.Animations.Add(v);
        return v;
    }

    // idle: two frames of [arm, head], every z a non-Klei 0.5 so a rewrite is visible.
    private static (AnimFile File, Animation Idle) Target()
    {
        var f = new AnimFile();
        f.Names.Add("idle");
        f.Names.Add("arm");
        f.Names.Add("head");
        var idle = Variant(f, "idle", (AnimFacing)255, "rig", [El("arm", 0), El("head", 0)], [El("arm", 1), El("head", 1)]);
        return (f, idle);
    }

    private static AnimClipPayload Payload(
        AnimClipKind kind,
        AnimElement[]? elements = null,
        AnimFrame[]? frames = null,
        Animation[]? variants = null,
        Dictionary<uint, string>? names = null
    ) => new(kind, elements ?? [], frames ?? [], variants ?? [], names ?? []);

    private static byte[] Bytes(AnimClipPayload p)
    {
        var file = new AnimFile();
        var holder = new Animation { Name = "x" };
        var elementFrame = new AnimFrame();
        elementFrame.Elements.AddRange(p.Elements);
        holder.Frames.Add(elementFrame);
        holder.Frames.AddRange(p.Frames);
        file.Animations.Add(holder);
        file.Animations.AddRange(p.Variants);
        return AnimBinary.Write(file);
    }

    private static byte[] Bytes(Animation v)
    {
        var file = new AnimFile();
        file.Animations.Add(v);
        return AnimBinary.Write(file);
    }

    private sealed class NoPages : IAtlasPages
    {
        public KtexLevel? Page(int index) => null;
    }

    private sealed class Source(string name) : IAnimSymbolSource
    {
        private readonly (BuildFile Build, BuildSymbol Symbol) quad = AnimCompositorTests.Quad(name, 4, 4);

        public ResolvedSymbol? Resolve(uint symbolHash) =>
            symbolHash == quad.Symbol.NameHash ? new ResolvedSymbol(quad.Build, quad.Symbol, new NoPages(), "test") : null;
    }

    [Fact]
    public void SerialiseThenParse_KeepsEveryBitOfElementsFramesAndVariants()
    {
        var odd = new AnimElement(
            1,
            2,
            3,
            -0f,
            0.1f,
            float.Epsilon,
            BitConverter.Int32BitsToSingle(0x7FC00001),
            float.MaxValue,
            -123.456f,
            1e-3f
        );
        var frame = new AnimFrame
        {
            X = -0f,
            Y = 0.3f,
            Width = 40.5f,
            Height = float.MinValue,
        };
        frame.Events.AddRange([7u, 4294967295u]);
        frame.Elements.Add(odd);
        var variant = new Animation
        {
            Name = "idle_loop",
            Facing = (AnimFacing)5,
            BankHash = H("wilson"),
            FrameRate = 29.97f,
        };
        variant.Frames.Add(frame);
        var names = new Dictionary<uint, string> { [H("wilson")] = "wilson", [H("arm")] = "arm" };

        foreach (
            var payload in new[]
            {
                Payload(AnimClipKind.Elements, elements: [odd], names: names),
                Payload(AnimClipKind.Frames, frames: [frame], names: names),
                Payload(AnimClipKind.Variants, variants: [variant], names: names),
            }
        )
        {
            var back = AnimClip.Parse(AnimClip.Serialise(payload));

            Assert.NotNull(back);
            Assert.Equal(payload.Kind, back!.Kind);
            Assert.Equal(names.OrderBy(k => k.Key), back.Names.OrderBy(k => k.Key));
            Assert.Equal(Bytes(payload), Bytes(back));
        }
    }

    [Fact]
    public void Serialise_WritesAJsonObjectTaggedWithTheVersionAndKind()
    {
        string text = AnimClip.Serialise(Payload(AnimClipKind.Frames, frames: [new AnimFrame()]));

        using var doc = JsonDocument.Parse(text);
        Assert.Equal("darkraise-dst-anim/1", AnimClip.Tag);
        Assert.Equal(AnimClip.Tag, doc.RootElement.GetProperty("tag").GetString());
        Assert.Equal("frames", doc.RootElement.GetProperty("kind").GetString());
    }

    [Fact]
    public void Parse_AcceptsAnEmptyPayloadOfTheRightVersion()
    {
        var payload = AnimClip.Parse(Valid);

        Assert.NotNull(payload);
        Assert.Equal(AnimClipKind.Elements, payload!.Kind);
        Assert.Empty(payload.Elements);
        Assert.Empty(payload.Frames);
        Assert.Empty(payload.Variants);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"tag\":\"darkraise-dst-anim/2\",\"kind\":\"elements\",\"names\":{},\"elements\":[]}")]
    [InlineData("{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"sprites\",\"names\":{},\"elements\":[]}")]
    [InlineData("{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"elements\",\"names\":{}}")]
    [InlineData("{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"elements\",\"names\":{},\"elements\":[[1,2,3,4,5,6,7,8,9]]}")]
    [InlineData(
        "{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"elements\",\"names\":{},\"elements\":[[4294967296,0,0,0,0,0,0,0,0,0]]}"
    )]
    [InlineData("{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"elements\",\"names\":{\"x\":\"arm\"},\"elements\":[]}")]
    [InlineData("{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"elements\",\"names\":{},\"elements\":[")]
    public void Parse_ReturnsNullForAnythingThatIsNotThisAppsPayload(string text)
    {
        Assert.Null(AnimClip.Parse(text));
    }

    [Fact]
    public void Parse_ReturnsNullForALoneSurrogate()
    {
        Assert.Null(AnimClip.Parse("\uD800"));
    }

    [Theory]
    [InlineData("{\"tag\":\"\\ud800\"}")]
    [InlineData("{\"tag\":\"darkraise-dst-anim/1\",\"kind\":\"\\ud800\"}")]
    public void Parse_ReturnsNullForAnEscapedLoneSurrogate(string text)
    {
        Assert.Null(AnimClip.Parse(text));
    }

    [Fact]
    public void Paste_Elements_InsertsAtTheIndex_RewritesZ_AndAppendsOnlyTheNamesTheElementsUse()
    {
        var (f, idle) = Target();
        var names = new Dictionary<uint, string>
        {
            [H("hand")] = "hand",
            [H("hand_layer")] = "hand_layer",
            [H("hat")] = "WRONG",
            [H("unused")] = "unused",
        };
        var before = f.Names.Entries.ToList();
        var otherFrame = idle.Frames[1].Elements.ToList();

        string? refusal = AnimClip.Paste(
            f,
            Payload(AnimClipKind.Elements, elements: [El("hand", 7), El("hat", 8)], names: names),
            idle,
            0,
            1,
            null,
            out var created
        );

        Assert.Null(refusal);
        Assert.Empty(created);
        var elements = idle.Frames[0].Elements;
        Assert.Equal(new[] { H("arm"), H("hand"), H("hat"), H("head") }, elements.Select(e => e.SymbolHash));
        for (int i = 0; i < 4; i++)
            Assert.Equal((float)((double)i / 4 * 10 - 5), elements[i].Z, 1e-5f);
        Assert.Equal(otherFrame, idle.Frames[1].Elements);
        Assert.Equal(before, f.Names.Entries.Take(before.Count));
        Assert.Equal(
            new[] { "hand", "hand_layer" }.OrderBy(KleiHash.Of),
            f.Names.Entries.Skip(before.Count).Select(e => e.Value)
        );
    }

    [Fact]
    public void Paste_Frames_InsertsDeepCopiesAtTheIndex_WithTheirEvents_AndMeasuresTheirBounds()
    {
        var (f, idle) = Target();
        var pasted = new AnimFrame
        {
            X = 0,
            Y = 0,
            Width = 0,
            Height = 0,
        };
        pasted.Events.Add(H("footstep"));
        pasted.Elements.Add(El("hand", 10, z: 9f) with { Ty = 20, SymbolFrame = 0 });
        var names = new Dictionary<uint, string>
        {
            [H("footstep")] = "footstep",
            [H("hand")] = "hand",
            [H("hand_layer")] = "hand_layer",
        };
        var stored0 = idle.Frames[0];
        var stored1 = idle.Frames[1];
        int known = f.Names.Entries.Count;

        string? refusal = AnimClip.Paste(
            f,
            Payload(AnimClipKind.Frames, frames: [pasted], names: names),
            idle,
            0,
            1,
            new Source("hand"),
            out _
        );

        Assert.Null(refusal);
        Assert.Equal(3, idle.Frames.Count);
        Assert.Same(stored0, idle.Frames[0]);
        Assert.Same(stored1, idle.Frames[2]);
        var copy = idle.Frames[1];
        Assert.NotSame(pasted, copy);
        pasted.Events.Clear();
        Assert.Equal(new[] { H("footstep") }, copy.Events);
        Assert.Equal(-5f, copy.Elements[0].Z, 1e-5f);
        Assert.Equal((10f, 20f, 4f, 4f), (copy.X, copy.Y, copy.Width, copy.Height));
        Assert.Equal(
            new[] { "footstep", "hand", "hand_layer" }.OrderBy(KleiHash.Of),
            f.Names.Entries.Skip(known).Select(e => e.Value)
        );
    }

    [Fact]
    public void Paste_Variants_CreatesDeepCopiesWithTheirBank_AndRefusesAnOverlapWithoutChangingTheFile()
    {
        var source = new AnimFile();
        var walk = Variant(source, "walk", Side, "rig", [El("arm", 1, z: -5f)], [El("arm", 2, z: -5f)]);
        var names = new Dictionary<uint, string>
        {
            [H("rig")] = "rig",
            [H("arm")] = "arm",
            [H("arm_layer")] = "arm_layer",
        };
        var payload = Payload(AnimClipKind.Variants, variants: [walk], names: names);
        var target = new AnimFile();

        Assert.Null(AnimClip.Paste(target, payload, null, 0, 0, null, out var created));

        var made = Assert.Single(created);
        Assert.Same(made, Assert.Single(target.Animations));
        Assert.NotSame(walk, made);
        Assert.Equal(Bytes(walk), Bytes(made));
        Assert.True(target.Names.TryGetName(H("rig"), out _));
        Assert.True(target.Names.TryGetName(H("arm"), out _));

        byte[] before = AnimBinary.Write(target);
        string? refusal = AnimClip.Paste(target, payload, null, 0, 0, null, out var again);

        Assert.NotNull(refusal);
        Assert.StartsWith("walk already has a variant facing ", refusal);
        Assert.EndsWith(" in bank rig.", refusal);
        Assert.Empty(again);
        Assert.Equal(before, AnimBinary.Write(target));
    }

    [Fact]
    public void Paste_Variants_IsAllOrNothing_WhenALaterVariantIsRefused()
    {
        var source = new AnimFile();
        var run = Variant(source, "run", AnimFacing.Up, "sprint", [El("arm", 1, z: -5f)]);
        var walk = Variant(source, "walk", Side, "rig", [El("arm", 1, z: -5f)]);
        var names = new Dictionary<uint, string>
        {
            [H("sprint")] = "sprint",
            [H("rig")] = "rig",
            [H("arm")] = "arm",
            [H("arm_layer")] = "arm_layer",
        };
        var target = new AnimFile();
        Variant(target, "walk", Side, "rig", [El("arm", 5, z: -5f)]);
        byte[] before = AnimBinary.Write(target);

        string? refusal = AnimClip.Paste(
            target,
            Payload(AnimClipKind.Variants, variants: [run, walk], names: names),
            null,
            0,
            0,
            null,
            out var created
        );

        Assert.NotNull(refusal);
        Assert.Empty(created);
        Assert.Equal(before, AnimBinary.Write(target));
    }

    [Fact]
    public void Paste_Variants_RefusesABankNoNameResolves()
    {
        var source = new AnimFile();
        var ghost = new Animation
        {
            Name = "idle",
            Facing = AnimFacing.Up,
            BankHash = H("ghost"),
            FrameRate = 30,
        };
        ghost.Frames.Add(new AnimFrame());
        var target = new AnimFile();
        byte[] before = AnimBinary.Write(target);

        string? refusal = AnimClip.Paste(
            target,
            Payload(AnimClipKind.Variants, variants: [ghost]),
            null,
            0,
            0,
            null,
            out var created
        );

        Assert.Equal("Enter a bank name.", refusal);
        Assert.Empty(created);
        Assert.Equal(before, AnimBinary.Write(target));
    }
}

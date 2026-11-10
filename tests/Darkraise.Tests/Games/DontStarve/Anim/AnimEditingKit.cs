namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;

/// <summary>Synthetic animation files and a symbol source over <see cref="BuildEditKit.Rig"/> for the animation editing tests.</summary>
internal static class AnimEditingKit
{
    public const AnimFacing All = (AnimFacing)255;

    // No Klei formula produces 7, so a test can tell whether an edit rewrote z.
    public const float StoredZ = 7f;

    // Two different names with the same Klei hash (found by search), for the hash rule.
    public const string CollideA = "tsfsujhri";
    public const string CollideB = "qvaoaazja";

    public static AnimElement El(
        string symbol,
        float tx = 0,
        float ty = 0,
        string? layer = null,
        uint symbolFrame = 0,
        float a = 1,
        float b = 0,
        float c = 0,
        float d = 1
    ) => new(KleiHash.Of(symbol), symbolFrame, KleiHash.Of(layer ?? symbol), a, b, c, d, tx, ty, StoredZ);

    /// <summary>A frame whose stored bounds are (x, 0, 10, 10).</summary>
    public static AnimFrame Frame(float x, params AnimElement[] elements)
    {
        var frame = new AnimFrame
        {
            X = x,
            Y = 0,
            Width = 10,
            Height = 10,
        };
        frame.Elements.AddRange(elements);
        return frame;
    }

    /// <summary>Appends a 30 fps variant whose bank name joins the file's name table.</summary>
    public static Animation Add(AnimFile file, string name, string bank, AnimFacing facing, params AnimFrame[] frames)
    {
        var v = new Animation
        {
            Name = name,
            Facing = facing,
            BankHash = file.Names.Add(bank),
            FrameRate = 30,
        };
        v.Frames.AddRange(frames);
        file.Animations.Add(v);
        return v;
    }

    public static byte[] Bytes(AnimFile file) => AnimBinary.Write(file);

    public static float[] Zs(AnimFrame frame) => [.. frame.Elements.Select(e => e.Z)];

    public static (float X, float Y, float W, float H) Box(AnimFrame frame) => (frame.X, frame.Y, frame.Width, frame.Height);

    public static (float X, float Y, float W, float H) Box(FrameBoundsResult r) => (r.X, r.Y, r.Width, r.Height);

    public static string[] Names(AnimFile file) => [.. file.Names.Entries.Select(e => e.Value)];

    /// <summary>Klei's z for element i of n (spec R2).</summary>
    public static float KleiZ(int i, int n) => (float)((double)i / n * 10.0 - 5.0);

    /// <summary>Resolves the rig's symbols arm and head; no page is decodable.</summary>
    public static IAnimSymbolSource Source(BuildEditKit.Rig rig) => new RigSource(rig);

    private sealed class NoPages : IAtlasPages
    {
        public KtexLevel? Page(int index) => null;
    }

    private sealed class RigSource(BuildEditKit.Rig rig) : IAnimSymbolSource
    {
        public ResolvedSymbol? Resolve(uint symbolHash) =>
            rig.Build.Symbols.FirstOrDefault(s => s.NameHash == symbolHash) is { } symbol
                ? new ResolvedSymbol(rig.Build, symbol, new NoPages(), "rig")
                : null;
    }
}

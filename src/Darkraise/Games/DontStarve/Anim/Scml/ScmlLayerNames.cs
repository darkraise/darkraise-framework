namespace Darkraise.Games.DontStarve.Anim.Scml;

/// <summary>The names Klei's compiler derives from a timeline name and an animation name.</summary>
public static class ScmlLayerNames
{
    private static readonly (string Suffix, AnimFacing Facing)[] Suffixes =
    [
        ("_up", AnimFacing.Up),
        ("_down", AnimFacing.Down),
        ("_side", AnimFacing.Left | AnimFacing.Right),
        ("_left", AnimFacing.Left),
        ("_right", AnimFacing.Right),
        ("_upside", AnimFacing.UpLeft | AnimFacing.UpRight),
        ("_downside", AnimFacing.DownLeft | AnimFacing.DownRight),
        ("_upleft", AnimFacing.UpLeft),
        ("_upright", AnimFacing.UpRight),
        ("_downleft", AnimFacing.DownLeft),
        ("_downright", AnimFacing.DownRight),
        ("_45s", AnimFacing.UpLeft | AnimFacing.UpRight | AnimFacing.DownLeft | AnimFacing.DownRight),
        ("_90s", AnimFacing.Up | AnimFacing.Down | AnimFacing.Left | AnimFacing.Right),
    ];

    private const AnimFacing AllFacings =
        AnimFacing.Right
        | AnimFacing.Up
        | AnimFacing.Left
        | AnimFacing.Down
        | AnimFacing.UpRight
        | AnimFacing.UpLeft
        | AnimFacing.DownRight
        | AnimFacing.DownLeft;

    /// <summary>main.cpp's two cuts at the first '0' and the first '1', then buildanimation.py's part after the last '/'.</summary>
    public static string Cut(string? timelineName)
    {
        string s = CutBefore(CutBefore(timelineName ?? "", '0'), '1');
        return s[(s.LastIndexOf('/') + 1)..];
    }

    // Klei tests found > 0, which is also true for npos, and substr(0, npos - 1) keeps the whole string; a digit at
    // index 0 leaves the name alone, and a cut drops the character before the digit too.
    private static string CutBefore(string s, char digit)
    {
        int found = s.IndexOf(digit, StringComparison.Ordinal);
        return found > 0 ? s[..(found - 1)] : s;
    }

    /// <summary>buildanimation.py's suffix rules: the first matching suffix is stripped and names the facings.</summary>
    public static (string Name, AnimFacing Facing) Facing(string animationName)
    {
        foreach (var (suffix, facing) in Suffixes)
        {
            if (animationName.EndsWith(suffix, StringComparison.Ordinal))
                return (animationName[..^suffix.Length], facing);
        }
        return (animationName, AllFacings);
    }
}

namespace Darkraise.Games.DontStarve.Anim.Export;

/// <summary>The animation name suffixes Klei's build script maps to facing masks.</summary>
public static class AnimFacingNames
{
    /// <summary>The suffix for exactly this mask, or null when no listed suffix has it.</summary>
    public static string? Suffix(AnimFacing facing) =>
        facing switch
        {
            AnimFacing.Up => "_up",
            AnimFacing.Down => "_down",
            AnimFacing.Left => "_left",
            AnimFacing.Right => "_right",
            AnimFacing.Left | AnimFacing.Right => "_side",
            AnimFacing.UpLeft | AnimFacing.UpRight => "_upside",
            AnimFacing.DownLeft | AnimFacing.DownRight => "_downside",
            AnimFacing.UpLeft => "_upleft",
            AnimFacing.UpRight => "_upright",
            AnimFacing.DownLeft => "_downleft",
            AnimFacing.DownRight => "_downright",
            AnimFacing.UpLeft | AnimFacing.UpRight | AnimFacing.DownLeft | AnimFacing.DownRight => "_45s",
            AnimFacing.Up | AnimFacing.Down | AnimFacing.Left | AnimFacing.Right => "_90s",
            _ => null,
        };
}

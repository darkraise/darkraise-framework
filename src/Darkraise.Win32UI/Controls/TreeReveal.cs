namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// The row geometry of a <see cref="TreeView"/> folder while it slides open or shut. The flat list is
/// already rebuilt when a reveal starts, so settled rows keep their list positions; this owns the band
/// under the toggled row and the shift of every row after it, in both directions of the mapping, so paint,
/// hover and every overlay agree on where a row is while it moves.
/// </summary>
internal sealed class TreeReveal
{
    private float _elapsed;
    private float _duration;

    public bool IsLive { get; private set; }

    public bool Expanding { get; private set; }

    /// <summary>Flat index of the toggled row.</summary>
    public int Anchor { get; private set; } = -1;

    /// <summary>Rows in the band: the new children of an expand, or the departed rows of a collapse.</summary>
    public int Count { get; private set; }

    /// <summary>The revealed fraction of the band: 0 to 1 while expanding, 1 to 0 while collapsing.</summary>
    public float Progress { get; private set; } = 1f;

    /// <summary>The rows a collapse took out of the flat list, painted inside the shrinking band.</summary>
    public IReadOnlyList<TreeNode> Departed { get; private set; } = [];

    public void Start(bool expanding, int anchor, int count, IReadOnlyList<TreeNode> departed, float durationMs)
    {
        if (count <= 0 || durationMs <= 0f)
        {
            Stop();
            return;
        }
        IsLive = true;
        Expanding = expanding;
        Anchor = anchor;
        Count = count;
        Departed = expanding ? [] : departed;
        _elapsed = 0f;
        _duration = durationMs;
        Progress = expanding ? 0f : 1f;
    }

    /// <returns>Whether the reveal is still live after this tick.</returns>
    public bool Tick(float deltaMs)
    {
        if (!IsLive)
            return false;
        _elapsed += deltaMs;
        float t = Math.Clamp(_elapsed / _duration, 0f, 1f);
        Progress = Expanding ? Easing.Entrance(t) : 1f - Easing.Exit(t);
        if (t >= 1f)
            Stop();
        return IsLive;
    }

    public void Stop()
    {
        IsLive = false;
        Departed = [];
        Progress = 1f;
        Anchor = -1;
        Count = 0;
    }

    public int BandTop(int rowHeight) => (Anchor + 1) * rowHeight;

    public int BandHeight(int rowHeight) => IsLive ? (int)MathF.Round(Progress * Count * rowHeight) : 0;

    /// <summary>How far the rows after the band sit from their settled position (negative while an
    /// expand is still short of its full height).</summary>
    public int Shift(int rowHeight) =>
        !IsLive ? 0
        : Expanding ? BandHeight(rowHeight) - Count * rowHeight
        : BandHeight(rowHeight);

    private int FirstShifted => Expanding ? Anchor + Count + 1 : Anchor + 1;

    public bool IsInBand(int flatIndex) => IsLive && Expanding && flatIndex > Anchor && flatIndex <= Anchor + Count;

    /// <summary>Top of flat row <paramref name="flatIndex"/> in content space, scroll not applied.</summary>
    public int RowTop(int flatIndex, int rowHeight)
    {
        int settled = flatIndex * rowHeight;
        return IsLive && flatIndex >= FirstShifted ? settled + Shift(rowHeight) : settled;
    }

    /// <summary>The flat row under content-space <paramref name="contentY"/>, or -1 on a departed row or
    /// past the last row. Idle, this is the settled <c>contentY / rowHeight</c>.</summary>
    public int FlatIndexAt(int contentY, int rowHeight, int flatCount)
    {
        if (rowHeight <= 0)
            return -1;
        int index;
        if (!IsLive || contentY < BandTop(rowHeight))
        {
            index = contentY / rowHeight;
        }
        else if (contentY < BandTop(rowHeight) + BandHeight(rowHeight))
        {
            index = Expanding ? contentY / rowHeight : -1;
        }
        else
        {
            index = (contentY - Shift(rowHeight)) / rowHeight;
        }
        return index >= 0 && index < flatCount ? index : -1;
    }
}

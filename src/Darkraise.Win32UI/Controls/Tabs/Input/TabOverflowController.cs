namespace Darkraise.Win32UI.Controls.Tabs.Input;

using System.Collections.Generic;
using Darkraise.Win32UI.Layout;

internal sealed class TabOverflowController
{
    private int _scrollOffset;
    private int _overflowAmount;
    private int _stripWidth;
    private const int WheelStep = 60;

    public int ScrollOffset => _scrollOffset;

    public void Configure(int overflowAmount, int stripWidth)
    {
        _overflowAmount = Math.Max(0, overflowAmount);
        _stripWidth = stripWidth;
        _scrollOffset = Math.Clamp(_scrollOffset, 0, _overflowAmount);
    }

    public void HandleWheel(int delta)
    {
        int step = delta > 0 ? -WheelStep : +WheelStep;
        _scrollOffset = Math.Clamp(_scrollOffset + step, 0, _overflowAmount);
    }

    public void ScrollIntoView(Rectangle tabBounds, int stripLeft, int stripWidth)
    {
        // tabBounds.X in layout space is already offset by -_scrollOffset; compute raw position
        int rawLeft = tabBounds.X + _scrollOffset;
        int rawRight = rawLeft + tabBounds.Width;

        if (rawLeft < stripLeft + _scrollOffset)
            _scrollOffset = Math.Max(0, rawLeft - stripLeft);
        else if (rawRight > stripLeft + _scrollOffset + stripWidth)
            _scrollOffset = Math.Clamp(rawRight - stripLeft - stripWidth, 0, _overflowAmount);
    }

    public IReadOnlyList<int> GetHiddenTabIndices(IReadOnlyList<Rectangle> tabBounds, int stripLeft, int stripWidth)
    {
        var hidden = new List<int>();
        int visibleLeft = stripLeft;
        int visibleRight = stripLeft + stripWidth;

        for (int i = 0; i < tabBounds.Count; i++)
        {
            var b = tabBounds[i];
            if (b.X + b.Width <= visibleLeft || b.X >= visibleRight)
                hidden.Add(i);
        }
        return hidden;
    }
}

namespace Darkraise.Win32UI.Controls.Tabs;

using System.Linq;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class TabControl
{
    private const float TurnMs = 1000;

    private bool _isTurning;

    internal bool IsTurningForTest => _isTurning;

    /// <summary>
    /// Shows a tab again after its <see cref="TabItem.Header"/>, <see cref="TabItem.Icon"/>, <see cref="TabItem.CustomIcon"/>,
    /// <see cref="TabItem.IsBusy"/>, <see cref="TabItem.Badge"/> or <see cref="TabItem.Tooltip"/> was changed. A tab that is not
    /// here does nothing.
    /// </summary>
    /// <param name="tab">The tab.</param>
    public void RefreshTab(TabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        int index = 0;
        while (index < _tabs.Count && !ReferenceEquals(_tabs[index], tab))
            index++;
        if (index == _tabs.Count)
            return;
        _layoutDirty = true;
        SyncTurning();
        if (index == _hoverIndex && _tooltip is not null)
            SyncTooltip();
        Invalidate();
    }

    /// <summary>The arcs stand still while the system shows no animations.</summary>
    private void SyncTurning()
    {
        bool turns = MotionSettings.AnimationsEnabled && _tabs.Any(static tab => tab.IsBusy);
        if (turns == _isTurning)
            return;
        _isTurning = turns;
        if (turns)
            StartFrameTicks();
        else
            StopFrameTicks();
    }

    private void StopTurning()
    {
        if (_isTurning)
            StopFrameTicks();
        _isTurning = false;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        foreach (TabItem tab in _tabs)
            if (tab.IsBusy)
                tab.BusyDegrees = (tab.BusyDegrees + deltaMs / TurnMs * 360f) % 360f;
        Invalidate();
    }
}

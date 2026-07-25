namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Sun/moon icon button wired directly to <see cref="ThemeManager"/> — click to flip between
/// <see cref="AppTheme.Light"/> and <see cref="AppTheme.Dark"/>. A thin composition over
/// <see cref="Swap"/>: <see cref="Swap.OnContent"/> is a moon glyph, <see cref="Swap.OffContent"/>
/// is a sun glyph, and <see cref="Swap.Animation"/> is <see cref="SwapAnimation.Rotate"/>. Chrome
/// (<see cref="Swap.Variant"/>) and the semantic tint (<see cref="Swap.Color"/>) are inherited from
/// <see cref="Swap"/> unchanged — this class adds no rendering or colour-resolution logic of its own.
/// </summary>
/// <remarks>
/// Two-state only: this control reads and writes the resolved <see cref="ThemeManager.Theme"/>
/// (Light/Dark) exclusively. <see cref="ThemeMode.System"/> is out of scope here and stays a
/// <see cref="ThemeSettings"/> concern. An external <see cref="ThemeManager.SetTheme"/> call —
/// e.g. from a <see cref="ThemeSettings"/> panel elsewhere in the app — resyncs this toggle's
/// visual state via the <see cref="ThemeManager.TokensChanged"/> subscription taken out here and
/// released in <see cref="OnDisposing"/>, mirroring <see cref="ThemeSettings"/>'s own pattern.
/// </remarks>
public class ThemeModeToggle : Swap
{
    // Guards against the resync setting IsOn from echoing straight back into ThemeManager.SetTheme
    // (mirrors ThemeSettings.SyncFromTheme's _syncing flag) — without it, every external theme
    // change would trigger a second, redundant SetTheme/TokensChanged round trip.
    private bool _syncingFromTheme;

    public ThemeModeToggle()
    {
        OnContent = new Icon { Kind = IconKind.Moon };
        OffContent = new Icon { Kind = IconKind.Sun };
        Animation = SwapAnimation.Rotate;
        SyncFromTheme();
        IsOnChanged += OnToggled;
        ThemeManager.TokensChanged += SyncFromTheme;
    }

    private void OnToggled(bool isOn)
    {
        if (_syncingFromTheme || IsDisposed)
            return;
        ThemeManager.SetTheme(isOn ? AppTheme.Dark : AppTheme.Light);
    }

    private void SyncFromTheme()
    {
        _syncingFromTheme = true;
        try
        {
            IsOn = ThemeManager.Theme == AppTheme.Dark;
        }
        finally
        {
            _syncingFromTheme = false;
        }
    }

    protected override void OnDisposing()
    {
        ThemeManager.TokensChanged -= SyncFromTheme;
        base.OnDisposing();
    }
}

using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// FR-SEL-08's Q. A mode of the active document rather than a rail tool (v0.34 D95): toggling it leaves the
/// selected tool alone, and the brush, pencil and eraser then paint the selection.
/// </summary>
public sealed class QuickMaskToggle(
    Func<IDocumentSelectionPort?> getSelection,
    Func<QuickMaskSettings> getSettings,
    Func<bool> strokeInFlight,
    Action<string> report,
    Func<bool>? canToggle = null,
    TimeProvider? time = null
)
{
    private bool _toggling;

    internal const string FinishingStroke = "Finishing the stroke.";
    internal const string OtherToolRefused = "Quick Mask is on. Paint with the brush, pencil or eraser, or press Q to leave it.";

    public event EventHandler? Changed;

    public bool IsOn => getSelection()?.IsQuickMask ?? false;

    public bool CanToggle => getSelection() is not null && (canToggle?.Invoke() ?? true);

    /// <summary>The tools that keep working in Quick Mask (v0.34 D96): the three that paint it and the three that only look.</summary>
    public static bool Allows(ToolId id) =>
        id is ToolId.Brush or ToolId.Pencil or ToolId.Eraser or ToolId.Hand or ToolId.Zoom or ToolId.Eyedropper;

    public async Task ToggleAsync()
    {
        if (_toggling || !CanToggle || getSelection() is not { } port)
            return;
        // v0.34 D101: an exit queued ahead of a stroke's commit makes the commit fail, and the session's
        // baseline restore would then show the mode again.
        if (strokeInFlight())
        {
            report(FinishingStroke);
            return;
        }
        _toggling = true;
        try
        {
            SelectionResult result;
            if (port.IsQuickMask)
            {
                result = await port.ExitQuickMaskAsync();
            }
            else
            {
                var settings = getSettings();
                result = await port.EnterQuickMaskAsync(
                    new ColorRgba(settings.R, settings.G, settings.B, 255),
                    (float)settings.Opacity
                );
            }
            if (result.RefusalReason is { } reason)
                report(reason);
        }
        finally
        {
            _toggling = false;
        }
        NotifyChanged();
    }

    // Longer than any keyboard's auto-repeat delay (Windows allows up to one second), so a held key's first
    // repeat still reads as a repeat.
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromMilliseconds(1200);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private int? _heldKey;
    private long _heldAt;

    /// <summary>
    /// The Q chord. A held key repeats its chord, and only the press that starts a hold toggles (D139). The hold
    /// ends when the key comes up on the canvas, or once no repeat has arrived for longer than a keyboard's repeat
    /// delay, in case the key came up somewhere the canvas could not hear it.
    /// </summary>
    public Task ChordAsync(int keyCode)
    {
        long now = _time.GetTimestamp();
        bool repeat = _heldKey == keyCode && _time.GetElapsedTime(_heldAt, now) < RepeatWindow;
        _heldKey = keyCode;
        _heldAt = now;
        return repeat ? Task.CompletedTask : ToggleAsync();
    }

    /// <summary>A key came up on the canvas; a hold of the chord's key ends with it.</summary>
    public void ChordReleased(int keyCode)
    {
        if (_heldKey == keyCode)
            _heldKey = null;
    }

    /// <summary>Leaves Quick Mask, keeping the selection it edited, and completes with whether it is off.</summary>
    public async Task<bool> TurnOffAsync()
    {
        if (!IsOn)
            return true;
        await ToggleAsync().ConfigureAwait(true);
        return !IsOn;
    }

    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

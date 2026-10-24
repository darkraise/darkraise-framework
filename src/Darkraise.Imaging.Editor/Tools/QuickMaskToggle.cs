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
    Func<bool>? canToggle = null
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

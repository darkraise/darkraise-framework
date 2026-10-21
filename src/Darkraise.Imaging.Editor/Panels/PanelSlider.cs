using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// A <see cref="Slider"/> that lets a test stage a real DRAG, for the panels that drive an interactive
/// session from one, and that shows a Sharpening preview while an Alt-held press lasts (D124).
///
/// <para><b>Why the drag seams exist.</b> The framework <see cref="Slider"/> raises the same
/// <c>ValueChanged</c> for a mouse drag and for an arrow key, and raises no drag terminator at all for
/// the latter (<c>Slider.OnKeyDown</c>). <see cref="Control.IsPressed"/> is the only discriminator, and
/// its setter is <c>protected internal</c> to the framework assembly — so a test in
/// <c>Darkfoto.App.Tests</c> cannot set it, and assigning <c>Value</c> from a test is therefore always
/// the KEYBOARD path however the test is named. Four tests in <c>PropertiesPanelViewTests</c> called
/// themselves drag tests on exactly that mechanism and were not.</para>
///
/// <para><b>The preview.</b> Alt is read once, at the press: a second Alt tap mid-drag would arm the menu
/// bar, and an Alt released mid-drag does not end the preview. Every way a press ends raises at least one
/// terminator — the left release, or <c>DragCancelled</c> for Escape, a lost capture, disabling and
/// disposal — and the flag makes <see cref="PreviewEnded"/> fire exactly once per
/// <see cref="PreviewStarted"/>, since after Escape the physical release can still arrive.</para>
/// </summary>
internal sealed class PanelSlider : Slider
{
    private bool _previewing;

    public PanelSlider() => DragCancelled += EndPreview;

    /// <summary>The preview an Alt-held press on this slider shows, or None for a slider that has none.</summary>
    internal SharpeningPreview Preview { get; init; }

    /// <summary>Whether an Alt-held press shows the clipping map (spec §7.4): Exposure, Whites and Blacks.</summary>
    internal bool ShowsClippingMap { get; init; }

    /// <summary>True when an Alt-held press starts the clipping map, false exactly once when that press ends.</summary>
    internal event Action<bool>? ClippingMapChanged;

    /// <summary>Where the press reads Alt from; the real key state outside tests.</summary>
    internal Func<KeyModifiers> ReadModifiers { get; init; } = () => CanvasControl.Modifiers.Current;

    internal event Action<SharpeningPreview>? PreviewStarted;

    internal event Action? PreviewEnded;

    /// <summary>Puts the control into the state a held mouse button leaves it in.</summary>
    internal void BeginDragForTest() => IsPressed = true;

    /// <summary>
    /// Ends the staged drag. Does NOT raise <c>DragCompleted</c> — a test that wants the release path
    /// raises that itself, so the press state and the terminator stay independently controllable, which
    /// is what the capture-loss case needs (a drag that ends with neither terminator).
    /// </summary>
    internal void EndDragForTest() => IsPressed = false;

    /// <summary>The <c>DragCancelled</c> terminator, which only the framework can raise.</summary>
    internal void CancelDragForTest() => EndPreview();

    /// <summary>The real press override, which a test cannot call because it is protected: it records the
    /// framework's pre-drag value, which is what lets disabling or disposing raise <c>DragCancelled</c>.</summary>
    internal void PressForTest(MouseButton button, int x, int y) => OnMouseDown(button, x, y);

    /// <summary>The real release override; see <see cref="PressForTest"/>.</summary>
    internal void ReleaseForTest(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    /// <summary>Whether a preview started by a press is still showing.</summary>
    internal bool IsPreviewing => _previewing;

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        // Before the base press, which posts the pressed value at once: that post must already be a
        // preview frame, or the grey arrives one frame late.
        BeginPress(button);
        base.OnMouseDown(button, x, y);
    }

    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        EndPress(button);
    }

    internal void BeginPress(MouseButton button)
    {
        if (button != MouseButton.Left || !Enabled || _previewing)
            return;
        if (Preview == SharpeningPreview.None && !ShowsClippingMap)
            return;
        if ((ReadModifiers() & KeyModifiers.Alt) == 0)
            return;
        _previewing = true;
        if (Preview != SharpeningPreview.None)
            PreviewStarted?.Invoke(Preview);
        if (ShowsClippingMap)
            ClippingMapChanged?.Invoke(true);
    }

    internal void EndPress(MouseButton button)
    {
        if (button == MouseButton.Left)
            EndPreview();
    }

    private void EndPreview()
    {
        if (!_previewing)
            return;
        _previewing = false;
        if (Preview != SharpeningPreview.None)
            PreviewEnded?.Invoke();
        if (ShowsClippingMap)
            ClippingMapChanged?.Invoke(false);
    }
}

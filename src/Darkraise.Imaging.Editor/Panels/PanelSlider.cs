using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// A <see cref="Slider"/> that lets a test stage a real DRAG, for the panels that drive an interactive
/// session from one.
///
/// <para><b>Why this exists.</b> The framework <see cref="Slider"/> raises the same
/// <c>ValueChanged</c> for a mouse drag and for an arrow key, and raises no drag terminator at all for
/// the latter (<c>Slider.OnKeyDown</c>). <see cref="Control.IsPressed"/> is the only discriminator, and
/// its setter is <c>protected internal</c> to the framework assembly — so a test in
/// <c>Darkfoto.App.Tests</c> cannot set it, and assigning <c>Value</c> from a test is therefore always
/// the KEYBOARD path however the test is named. Four tests in <c>PropertiesPanelViewTests</c> called
/// themselves drag tests on exactly that mechanism and were not.</para>
///
/// <para>A derived type can reach the setter, which is the whole of what this class adds. It changes
/// no behaviour: every member below is a test seam, and nothing in the shipping paint or input path
/// consults them.</para>
/// </summary>
internal sealed class PanelSlider : Slider
{
    /// <summary>Puts the control into the state a held mouse button leaves it in.</summary>
    internal void BeginDragForTest() => IsPressed = true;

    /// <summary>
    /// Ends the staged drag. Does NOT raise <c>DragCompleted</c> — a test that wants the release path
    /// raises that itself, so the press state and the terminator stay independently controllable, which
    /// is what the capture-loss case needs (a drag that ends with neither terminator).
    /// </summary>
    internal void EndDragForTest() => IsPressed = false;
}

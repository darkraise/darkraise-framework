namespace Darkraise.Win32UI.Input;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Implemented by a <see cref="Control"/> that accepts drops from a <c>DragSession</c>. The session offers
/// the drag to the nearest enabled <see cref="IDropTarget"/> among the control under the pointer and its
/// ancestors, so a container or a subclass can take drops for a control that knows nothing about them. Positions
/// are in the target's own coordinates, like <see cref="Control.OnMouseMove"/>.
/// </summary>
public interface IDropTarget
{
    /// <summary>
    /// Called on every pointer move and modifier change over the target. Returns the effects the target accepts at
    /// <paramref name="position"/>: <see cref="DragEffects.None"/> to refuse, one flag, or several to let the
    /// modifiers choose (see <c>DragSession</c>).
    /// </summary>
    DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers);

    /// <summary>The pointer left the target, or the drag ended without dropping on it. Clear any drop feedback.</summary>
    void OnDragLeave();

    /// <summary>The button was released over the target; <paramref name="effect"/> is a single flag it accepted there.</summary>
    void OnDrop(DragData data, Point position, DragEffects effect);
}

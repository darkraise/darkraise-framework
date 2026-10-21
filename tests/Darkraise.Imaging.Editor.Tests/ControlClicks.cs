using System.Reflection;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Raises <see cref="Control.Click"/> as a real click eventually would, without one: the field-like event can only be
/// raised from inside <see cref="Control"/>, so this reads its backing field instead.
/// </summary>
internal static class ControlClicks
{
    internal static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(nameof(Control.Click), BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action?)field!.GetValue(control))?.Invoke();
    }
}

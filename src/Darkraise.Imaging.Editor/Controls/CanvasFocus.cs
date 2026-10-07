using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Controls;

/// <summary>
/// Hands keyboard focus back to the canvas after a field commits, so tool letters, [ ] and Space keep
/// reaching it (v0.32, D73). Scoped by control rather than process-wide (editor spec §10.8): a workspace
/// registers the parts it owns and a host the controls it docks beside them, and a field returns focus
/// through its nearest registered ancestor, so two editors in one process never take each other's focus.
/// </summary>
public static class CanvasFocus
{
    private static readonly ConditionalWeakTable<Control, Action> Scopes = new();

    public static IDisposable Register(Control scope, Action returnFocus)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(returnFocus);
        Scopes.AddOrUpdate(scope, returnFocus);
        return new Registration(scope, returnFocus);
    }

    /// <summary>
    /// Inside a dialog the canvas sits behind a modal: focus stays in the dialog, so its Enter and Escape
    /// still reach it and tool letters cannot act on the document behind it.
    /// </summary>
    public static void ReturnFrom(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        for (Control? c = control.Parent; c is not null; c = c.Parent)
        {
            if (c is ModalDialog)
                return;
            if (Scopes.TryGetValue(c, out var returnFocus))
            {
                returnFocus();
                return;
            }
        }
    }

    /// <summary>Removes its own entry only: a later registration of the same scope replaced it and outlives it.</summary>
    private sealed class Registration(Control scope, Action returnFocus) : IDisposable
    {
        private Control? _scope = scope;

        public void Dispose()
        {
            if (
                Interlocked.Exchange(ref _scope, null) is { } registered
                && Scopes.TryGetValue(registered, out var current)
                && ReferenceEquals(current, returnFocus)
            )
                Scopes.Remove(registered);
        }
    }
}

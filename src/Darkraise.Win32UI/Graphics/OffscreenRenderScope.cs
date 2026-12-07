namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// Keeps an offscreen render of an on-screen tree from writing the paint record partial repaint reads: the
/// record must describe what the screen shows, and a capture that paints a moved control would make the next
/// partial repaint skip the box the screen still shows it in. A detached tree has no screen to disagree with,
/// so its renders keep recording, even inside the capture of a shown tree. Only the paint record and the state
/// that checks <see cref="IsGating"/> are kept: layout, hit-test and scroll state that other controls compute
/// while painting follows the last render, so a capture of a shown tree at a size other than its on-screen size
/// can leave it describing the capture until the next on-screen paint.
/// </summary>
internal sealed class OffscreenRenderScope : IDisposable
{
    [ThreadStatic]
    private static int t_depth;

    private readonly bool _gating;
    private readonly int _lifted;
    private bool _disposed;

    private OffscreenRenderScope(bool gating)
    {
        _gating = gating;
        if (gating)
            t_depth++;
        else
            _lifted = Lift();
    }

    internal static bool IsGating => t_depth > 0;

    internal static OffscreenRenderScope Open(Control? root) => new(root is not null && IsShownTree(root));

    /// <summary>
    /// Lifts the scopes already open for an on-screen paint, which must record; a scope opened inside it gates
    /// as any other.
    /// </summary>
    internal static IDisposable Suspend() => new Suspension();

    internal static bool IsShownTree(Control root)
    {
        var top = root;
        while (top.Parent is { } parent)
            top = parent;
        return top switch
        {
            Window window => window.IsMarkedShownForTest || IsVisible(window),
            Popover popover => popover.IsMarkedShownForTest || IsVisible(popover),
            // A root with its own native window (a notification banner), or one a host attached through its owner
            // window without parenting it.
            _ => IsVisible(top) || top.OwnerWindow is { } host && (host.IsMarkedShownForTest || IsVisible(host)),
        };
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_gating)
            t_depth--;
        else
            t_depth += _lifted;
    }

    // A lift gives back only the depth it took, not the depth it found: a scope opened inside it and disposed after it
    // has already undone its own increment.
    private static int Lift()
    {
        var lifted = t_depth;
        t_depth = 0;
        return lifted;
    }

    private static bool IsVisible(Control top) => top.Handle != IntPtr.Zero && NativeMethods.IsWindowVisible(top.Handle);

    private sealed class Suspension : IDisposable
    {
        private readonly int _lifted = Lift();
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            t_depth += _lifted;
        }
    }
}

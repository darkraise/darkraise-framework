namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// Keeps an offscreen render of an on-screen tree from writing the paint record partial repaint reads: the
/// record must describe what the screen shows, and a capture that paints a moved control would make the next
/// partial repaint skip the box the screen still shows it in. A detached tree has no screen to disagree with,
/// so its renders keep recording.
/// </summary>
internal sealed class OffscreenRenderScope : IDisposable
{
    [ThreadStatic]
    private static int t_depth;

    private bool _gating;

    private OffscreenRenderScope(bool gating)
    {
        _gating = gating;
        if (gating)
            t_depth++;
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
            _ => false,
        };
    }

    public void Dispose()
    {
        if (!_gating)
            return;
        _gating = false;
        t_depth--;
    }

    private static bool IsVisible(Control top) => top.Handle != IntPtr.Zero && NativeMethods.IsWindowVisible(top.Handle);

    private sealed class Suspension : IDisposable
    {
        private readonly int _saved;
        private bool _disposed;

        public Suspension()
        {
            _saved = t_depth;
            t_depth = 0;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            t_depth = _saved;
        }
    }
}

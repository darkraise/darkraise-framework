namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Toast queue manager — mirrors the web template's <c>&lt;Sonner&gt;</c>.
/// Attach to a Window via <see cref="Show(string, ToastVariant)"/>; toasts
/// stack from the bottom-right and auto-dismiss after their lifetime.
/// </summary>
/// <remarks>
/// Win32UI already has a <see cref="Toast"/> control for single-toast
/// rendering. Sonner is the manager layer that orchestrates multiple
/// concurrent toasts with auto-dismiss timers. First-cut: a basic
/// queue + Toast spawner. Animation in/out and swipe-to-dismiss are
/// deferred to a follow-up.
/// </remarks>
public class Sonner : Panel, IFrameTickable
{
    public enum ToastVariant
    {
        Default,
        Destructive,
        Success,
        Warning,
        Info,
    }

    public Sonner()
    {
        Padding = new Padding(16);
        Layout = new StackLayout(Orientation.Vertical, 8) { Align = StackAlign.End, Justify = StackJustify.End };
    }

    private readonly System.Collections.Generic.List<ActiveToast> _active = [];
    private Graphics.FrameScheduler? _scheduler;

    public System.TimeSpan DefaultLifetime { get; set; } = System.TimeSpan.FromSeconds(4);

    public void Show(string message, ToastVariant variant = ToastVariant.Default)
    {
        var toast = new Toast { Message = message };
        Add(toast);
        _active.Add(new ActiveToast(toast, System.Environment.TickCount64 + (long)DefaultLifetime.TotalMilliseconds));
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (_scheduler is null && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            _scheduler = fs;
            _scheduler.RegisterContinuous(this);
        }
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        long now = System.Environment.TickCount64;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (now >= _active[i].ExpiresAt)
            {
                Remove(_active[i].Control);
                _active.RemoveAt(i);
            }
        }
    }

    private sealed record ActiveToast(Toast Control, long ExpiresAt);
}

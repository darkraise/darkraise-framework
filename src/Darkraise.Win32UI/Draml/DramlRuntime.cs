namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// Support surface for draml-COMPILED views (the source generator's output). Not intended for
/// hand-written code — the runtime loader has richer internal equivalents.
/// </summary>
public static class DramlRuntime
{
    /// <summary>Disposes <paramref name="subscription"/> with the control's window tree.</summary>
    public static void Track(Control control, IDisposable subscription)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(subscription);
        BindingExtensions.Track(control, subscription);
    }

    /// <summary>Runs on the UI thread while the pump is running; inline otherwise.</summary>
    public static void Marshal(Action apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (!MessageLoop.IsRunning || MessageLoop.CheckAccess())
            apply();
        else
            MessageLoop.BeginInvoke(apply);
    }

    public sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

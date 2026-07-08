namespace Darkraise.Win32UI.Core;

/// <summary>
/// SynchronizationContext backed by the Win32UI <see cref="MessageLoop"/>. Installed on the UI
/// thread by <see cref="MessageLoop.Initialize"/> so that <c>await</c> continuations in
/// ViewModels and event handlers resume on the UI thread instead of the thread pool.
/// </summary>
public sealed class Win32UISynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => MessageLoop.BeginInvoke(() => d(state));

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (MessageLoop.CheckAccess())
        {
            d(state);
            return;
        }

        MessageLoop.Invoke(() => d(state));
    }

    public override SynchronizationContext CreateCopy() => new Win32UISynchronizationContext();
}

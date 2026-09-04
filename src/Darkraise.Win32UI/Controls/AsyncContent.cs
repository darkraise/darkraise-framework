namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A one-child host that shows a placeholder while its data loads off the UI thread, then swaps in the
/// real content. The fix side of <see cref="UiThreadWatchdog"/>: a screen that reads the filesystem,
/// hashes a tree, or calls out over the network to decide what to render puts that work here instead of
/// in its build method, and the window keeps pumping while it runs.
///
/// <para><b>The split is deliberate.</b> <c>load</c> runs on a <see cref="ThreadPool"/> worker and must
/// touch nothing but its own inputs — no controls, no theme, no view-model state. <c>build</c> runs on the
/// UI thread with the loaded data and does the control construction. Building controls off-thread is not
/// supported: they read theme tokens and measure text through DirectWrite, neither of which is safe from a
/// worker. Same contract the deferred cover loader in the modder app already follows.</para>
///
/// <para>Loading starts at construction, not on first paint, so a host built and never shown still pays for
/// its load. Build it when you intend to show it. <see cref="Control.Dispose"/> cancels: a load still in
/// flight when the host goes away never calls back, so its result cannot touch a disposed tree.</para>
///
/// <example><code>
/// AsyncContent.For(
///     load: ct => registry.GetStatus(project),      // off the UI thread
///     build: status => new SyncChip { Status = status });
/// </code></example>
/// </summary>
public sealed class AsyncContent : Panel
{
    private readonly CancellationTokenSource _cts = new();
    private bool _settled;

    private AsyncContent(Control placeholder)
    {
        Add(placeholder);
    }

    /// <summary>
    /// Build a host that runs <paramref name="load"/> off the UI thread and then <paramref name="build"/> on
    /// it. See the type remarks for which delegate may touch what.
    /// </summary>
    /// <param name="load">The off-thread work. Receives a token cancelled when the host is disposed; long
    /// loads should check it. Returning is enough — a cancelled load's result is discarded either way.</param>
    /// <param name="build">Turns the loaded value into the content control. Runs on the UI thread.</param>
    /// <param name="placeholder">Shown until the load lands. Defaults to a centered spinner. Prefer passing
    /// something the size of the eventual content, so the swap doesn't make the surrounding layout jump.</param>
    /// <param name="onError">Builds the content shown when <paramref name="load"/> or <paramref name="build"/>
    /// throws. Runs on the UI thread. Defaults to a muted one-line message.</param>
    public static AsyncContent For<T>(
        Func<CancellationToken, T> load,
        Func<T, Control> build,
        Control? placeholder = null,
        Func<Exception, Control>? onError = null
    )
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(build);

        var host = new AsyncContent(placeholder ?? DefaultPlaceholder());
        host.Start(ct => load(ct), value => build((T)value!), onError);
        return host;
    }

    /// <summary>True once the load has landed (or failed) and the content has replaced the placeholder.</summary>
    public bool IsLoaded => _settled;

    /// <summary>Raised on the UI thread right after the content swap, successful or not.</summary>
    public event Action? Settled;

    private void Start(Func<CancellationToken, object?> load, Func<object?, Control> build, Func<Exception, Control>? onError)
    {
        var token = _cts.Token;

        ThreadPool.QueueUserWorkItem(_ =>
        {
            object? value = null;
            Exception? failure = null;
            try
            {
                value = load(token);
            }
            catch (OperationCanceledException)
            {
                return; // the host is gone; there is nothing left to show the result on
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            ToUiThread(() =>
            {
                if (_settled || token.IsCancellationRequested || IsDisposed)
                    return;
                _settled = true;

                Control content;
                try
                {
                    content = failure is not null ? BuildError(failure, onError) : build(value);
                }
                catch (Exception ex)
                {
                    content = BuildError(ex, onError);
                }

                Swap(content);
                Settled?.Invoke();
            });
        });
    }

    private void Swap(Control content)
    {
        // Remove disposes the subtree, which is what releases the placeholder spinner's continuous-tick
        // registration. Detaching instead would leave it ticking and repaint the window forever.
        while (Children.Count > 0)
            Remove(Children[0]);

        Add(content);
        // Content almost never measures to the placeholder's size, so the ancestors that already arranged
        // around the placeholder have to measure again — Add's own PerformLayout only reaches downward.
        RequestHostLayout();
        Invalidate();
    }

    private static Control BuildError(Exception ex, Func<Exception, Control>? onError)
    {
        if (onError is not null)
            return onError(ex);
        return new Label
        {
            Text = ex.Message,
            TextColor = Theming.ThemeColor.Muted,
            FontSizeKind = Theming.FontSize.Small,
        };
    }

    private static Control DefaultPlaceholder()
    {
        var host = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Center, Justify = StackJustify.Center },
        };
        host.Add(new Spinner { Variant = Spinner.SpinnerVariant.Muted });
        return host;
    }

    private static void ToUiThread(Action action)
    {
        if (MarshalForTest is { } marshal)
        {
            marshal(action);
            return;
        }

        // IsInitialized, NOT IsRunning: a load kicked off while the app is still starting up can finish
        // before MessageLoop.Run begins pumping, and IsRunning is false for that whole window. Treating
        // that as "no UI thread" and swapping inline mutates the control tree from a ThreadPool worker
        // while the UI thread is laying it out — observed as "Collection was modified" thrown out of
        // Panel.PerformLayout. Posting is always safe: the queue drains as soon as the pump starts.
        if (MessageLoop.IsInitialized)
            MessageLoop.BeginInvoke(action);
        else
            action(); // no UI thread exists at all (unit tests): inline is the only option
    }

    protected override void OnDisposing()
    {
        // Cancel but do NOT dispose: a load still running holds this token, and disposing the source out
        // from under a worker that is waiting on CancellationToken.WaitHandle throws ObjectDisposedException
        // on that worker. The source is unreachable after this and collectable; its wait handle, if one was
        // ever materialized, is a finalizable SafeHandle.
        _cts.Cancel();
        base.OnDisposing();
    }

    /// <summary>Test seam: replaces the UI-thread hop so a test can settle the host deterministically.</summary>
    internal static Action<Action>? MarshalForTest;
}

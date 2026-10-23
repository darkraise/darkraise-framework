using System.Globalization;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>The region picker's live match: how often the selection appears in the overlay's snapshot.</summary>
internal static class LiveMatch
{
    internal static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(150);

    internal static string Line(IReadOnlyList<ImageMatch> matches) =>
        matches.Count switch
        {
            0 => "no match",
            1 => $"1 match, best {Best(matches)}",
            _ => string.Create(CultureInfo.InvariantCulture, $"{matches.Count} matches, best {Best(matches)}"),
        };

    internal static bool Matchable(AutoRect selection) => selection.Width >= 2 && selection.Height >= 2;

    /// <summary>The line for <paramref name="selection"/>, in snapshot pixels, matched against the whole snapshot.</summary>
    internal static string Run(ImageData snapshot, AutoRect selection, double minScore, CancellationToken cancellationToken)
    {
        var template = snapshot.SubImage(selection.Left, selection.Top, selection.Width, selection.Height);
        return Line(ImageFinder.MatchAll(snapshot, template, minScore, cancellationToken));
    }

    static string Best(IReadOnlyList<ImageMatch> matches) =>
        matches.Max(match => match.Score).ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>
/// Runs the live match off the overlay thread, once per selection that stays put for the delay; a newer selection
/// cancels the run pending or in flight, so only the newest one is reported.
/// </summary>
internal sealed class LiveMatchRunner(
    Func<AutoRect, CancellationToken, string> run,
    Action<AutoRect, string> report,
    TimeSpan delay
) : IDisposable
{
    readonly object _gate = new();
    CancellationTokenSource? _current;
    bool _disposed;

    public void Request(AutoRect selection)
    {
        CancellationTokenSource next;
        lock (_gate)
        {
            if (_disposed)
                return;
            _current?.Cancel();
            next = _current = new CancellationTokenSource();
        }
        // A zero delay completes synchronously, so without Task.Run the match would run on the overlay thread.
        _ = Task.Run(() => RunAsync(selection, next));
    }

    public void Cancel()
    {
        lock (_gate)
            _current?.Cancel();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _current?.Cancel();
        }
    }

    async Task RunAsync(AutoRect selection, CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            await Task.Delay(delay, token).ConfigureAwait(false);
            var line = run(selection, token);
            token.ThrowIfCancellationRequested();
            report(selection, line);
        }
        catch (OperationCanceledException) { }
        finally
        {
            // Cleared under the gate before it is disposed, so Request and Cancel never cancel a disposed source.
            lock (_gate)
            {
                if (ReferenceEquals(_current, source))
                    _current = null;
            }
            source.Dispose();
        }
    }
}

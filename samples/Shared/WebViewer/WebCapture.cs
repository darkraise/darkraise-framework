using System.Text.Json;

namespace Darkraise.Samples.WebViewer;

/// <summary>What keeps a capture from running on: every failure is an exit code, and a step that does not come back ends it.</summary>
internal static class WebCapture
{
    internal static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Runs a capture to its exit code: 0, or 1 with the reason. Nothing awaits one in its hidden window.</summary>
    internal static async Task<int> RunAsync(Func<Task> capture, TextWriter errors)
    {
        try
        {
            await capture();
            return 0;
        }
        catch (Exception e)
        {
            errors.WriteLine($"darkraise-webview: {e.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Calls <paramref name="end"/>, on another thread, unless it is disposed before the step's own time and
    /// <paramref name="timeout"/> are over: a page's alert keeps the window's thread until someone closes the box.
    /// </summary>
    internal static Timer Limit(JsonElement step, TimeSpan timeout, Action end)
    {
        double own =
            step.ValueKind == JsonValueKind.Object
            && step.TryGetProperty("advance", out JsonElement time)
            && time.ValueKind == JsonValueKind.Number
                ? Math.Clamp(time.GetDouble(), 0, TimeSpan.FromDays(1).TotalMilliseconds)
                : 0;
        return new Timer(_ => end(), null, timeout + TimeSpan.FromMilliseconds(own), Timeout.InfiniteTimeSpan);
    }
}

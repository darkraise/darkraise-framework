namespace Darkraise.Imaging.Serving;

// What a test observes of one serve on its own flow: each target or encode buffer Serving creates, and each run of rows
// an output's chain writes after resizing. A hook may throw or cancel the serve's token.
internal static class ServingTestSeams
{
    private static readonly AsyncLocal<Hooks?> Current = new();

    public static void BufferCreated(Pixels.PixelBuffer buffer) => Current.Value?.Buffers?.Invoke(buffer);

    public static void ResizedRows(int output, int y, int rowCount) => Current.Value?.Rows?.Invoke(output, y, rowCount);

    // Installs the hooks for the calling flow until the result is disposed.
    internal static IDisposable Observe(Action<Pixels.PixelBuffer>? buffers = null, Action<int, int, int>? rows = null)
    {
        Hooks? previous = Current.Value;
        Current.Value = new Hooks(buffers, rows);
        return new Restore(previous);
    }

    private sealed record Hooks(Action<Pixels.PixelBuffer>? Buffers, Action<int, int, int>? Rows);

    private sealed class Restore(Hooks? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

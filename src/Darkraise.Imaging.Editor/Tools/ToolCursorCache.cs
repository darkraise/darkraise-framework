using System.Diagnostics;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// Builds each (<see cref="ToolCursor"/>, pixel size) once and keeps it for the process: the set is bounded by
/// the tool table times the DPIs in use, so nothing is ever evicted. A key that fails to build is remembered and
/// resolves to null, so the canvas shows the tool's stock cursor instead of rebuilding on every move.
/// <see cref="Get"/> locks: <see cref="Shared"/> is process-wide, and test classes that run in parallel each
/// drive a canvas through it.
/// </summary>
public sealed class ToolCursorCache
{
    private readonly Func<ToolCursor, int, CustomCursor> _build;
    private readonly Dictionary<(ToolCursor, int), CustomCursor> _built = [];
    private readonly HashSet<(ToolCursor Cursor, int Size)> _failed = [];
    private readonly Lock _gate = new();

    public ToolCursorCache()
        : this(static (cursor, size) => CustomCursor.FromGlyph(cursor.Glyph, cursor.Hotspot, cursor.Badge, size)) { }

    internal ToolCursorCache(Func<ToolCursor, int, CustomCursor> build) => _build = build;

    public static ToolCursorCache Shared { get; } = new();

    internal int BuildCountForTest { get; private set; }

    internal IReadOnlyCollection<(ToolCursor Cursor, int Size)> FailedForTest => _failed;

    public CustomCursor? Get(ToolCursor cursor, int pixelSize)
    {
        lock (_gate)
            return GetLocked(cursor, pixelSize);
    }

    private CustomCursor? GetLocked(ToolCursor cursor, int pixelSize)
    {
        var key = (cursor, pixelSize);
        if (_built.TryGetValue(key, out var hit))
            return hit;
        if (_failed.Contains(key))
            return null;
        BuildCountForTest++;
        try
        {
            var made = _build(cursor, pixelSize);
            _built[key] = made;
            return made;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _failed.Add(key);
            Trace.TraceWarning($"Tool cursor {cursor} at {pixelSize} px could not be built: {ex.Message}");
            return null;
        }
    }
}

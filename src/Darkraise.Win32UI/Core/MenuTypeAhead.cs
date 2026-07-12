namespace Darkraise.Win32UI.Core;

/// <summary>
/// Pure type-ahead buffer for the menu family: accumulates typed characters and finds the next
/// enabled item whose label starts with the buffer, wrapping. The buffer resets when the gap since
/// the last keystroke exceeds <see cref="ResetMs"/> milliseconds. A monotonic clock is injectable
/// so the timeout reset is deterministic in tests. HWND-free and free of side effects beyond its
/// own buffer — the caller commits the returned index.
/// </summary>
internal sealed class MenuTypeAhead
{
    private const long ResetMs = 1000;
    private readonly Func<long> _nowMs;
    private string _buffer = "";
    private long _lastMs;

    public MenuTypeAhead(Func<long>? nowMs = null) => _nowMs = nowMs ?? (static () => Environment.TickCount64);

    /// <summary>Clear the buffer — e.g. when the menu closes.</summary>
    public void Reset()
    {
        _buffer = "";
        _lastMs = 0;
    }

    /// <summary>
    /// Append <paramref name="c"/> to the buffer (resetting first when it timed out) and return the
    /// index of the next enabled, matching item searching from <paramref name="currentIndex"/> + 1
    /// and wrapping, or -1 when nothing matches (the caller then leaves the highlight unchanged). A
    /// buffer of a single repeated letter cycles through items starting with that letter.
    /// </summary>
    public int Append(char c, int count, int currentIndex, Func<int, string> textOf, Func<int, bool> isEnabled)
    {
        long now = _nowMs();
        if (now - _lastMs > ResetMs)
            _buffer = "";
        _lastMs = now;
        _buffer += c;

        // A single repeated letter matches on that one letter (stepping past the current row),
        // so "m","m","m" cycles the M items; any other buffer matches the whole typed prefix.
        string match = AllSameChar(_buffer) ? _buffer[..1] : _buffer;
        return RovingIndex.Move(
            count,
            currentIndex,
            1,
            wrap: true,
            i => isEnabled(i) && textOf(i).StartsWith(match, StringComparison.OrdinalIgnoreCase)
        );
    }

    private static bool AllSameChar(string s)
    {
        for (int i = 1; i < s.Length; i++)
            if (char.ToUpperInvariant(s[i]) != char.ToUpperInvariant(s[0]))
                return false;
        return true;
    }
}

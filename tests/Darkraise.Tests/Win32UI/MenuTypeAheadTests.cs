namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;
using Xunit;

/// <summary>
/// Task 4.5c (ON-7): the shared, pure type-ahead buffer used by both menu surfaces
/// (<see cref="Darkraise.Win32UI.Controls.MenuPopup"/> and
/// <see cref="Darkraise.Win32UI.Controls.MenuItemsView"/>). Deterministic clock so the ~1000ms
/// reset is testable without wall time.
/// </summary>
public class MenuTypeAheadTests
{
    private static readonly string[] Fruits = ["Apple", "Avocado", "Banana", "Cherry"];

    private static (MenuTypeAhead Ta, System.Func<long> Clock) NewAt(long start)
    {
        long[] now = [start];
        var ta = new MenuTypeAhead(() => now[0]);
        return (ta, () => now[0]);
    }

    private static int Type(MenuTypeAhead ta, char c, int current, string[] labels) =>
        ta.Append(c, labels.Length, current, i => labels[i], _ => true);

    [Fact]
    public void PrefixMatch_JumpsToNextMatchingLabel()
    {
        long now = 100;
        var ta = new MenuTypeAhead(() => now);
        string[] labels = ["Copy", "Cut", "Paste"];

        Assert.Equal(0, Type(ta, 'c', -1, labels)); // "c" → Copy
        Assert.Equal(1, Type(ta, 'u', 0, labels)); // "cu" (multi-char prefix) → Cut
    }

    [Fact]
    public void NoMatch_ReturnsMinusOne_HighlightUnchanged()
    {
        long now = 100;
        var ta = new MenuTypeAhead(() => now);
        Assert.Equal(-1, Type(ta, 'z', 1, Fruits));
    }

    [Fact]
    public void RepeatedSingleLetter_CyclesThroughMatches()
    {
        long now = 100;
        var ta = new MenuTypeAhead(() => now);

        Assert.Equal(0, Type(ta, 'a', -1, Fruits)); // Apple
        Assert.Equal(1, Type(ta, 'a', 0, Fruits)); // Avocado (buffer "aa" → single 'a', steps past)
        Assert.Equal(0, Type(ta, 'a', 1, Fruits)); // wraps back to Apple
    }

    [Fact]
    public void Search_WrapsFromEnd()
    {
        long now = 100;
        var ta = new MenuTypeAhead(() => now);
        // Current on Cherry(3): typing 'a' searches from 4 → wraps → Apple(0).
        Assert.Equal(0, Type(ta, 'a', 3, Fruits));
    }

    [Fact]
    public void BufferResets_AfterTimeout()
    {
        long now = 1000;
        var ta = new MenuTypeAhead(() => now);
        string[] labels = ["Copy", "Cut", "Paste"];

        Assert.Equal(0, Type(ta, 'c', -1, labels)); // "c" → Copy
        now += 2000; // longer than the 1000ms reset window
        // Buffer reset: a fresh "p" matches Paste, not the stale "cp".
        Assert.Equal(2, Type(ta, 'p', 0, labels));
    }

    [Fact]
    public void SkipsDisabledAndSeparatorRows()
    {
        long now = 100;
        var ta = new MenuTypeAhead(() => now);
        string[] labels = ["Save", "Save As", "Send"];
        // Row 0 and 1 disabled; only Send(2) is eligible for the 's' prefix.
        int result = ta.Append('s', labels.Length, -1, i => labels[i], i => i == 2);
        Assert.Equal(2, result);
    }

    [Fact]
    public void CaseInsensitive_Match()
    {
        long now = 100;
        var ta = new MenuTypeAhead(() => now);
        Assert.Equal(2, Type(ta, 'B', -1, Fruits)); // uppercase 'B' matches "Banana"
    }
}

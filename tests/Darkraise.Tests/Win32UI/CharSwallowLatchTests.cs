namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;

/// <summary>
/// The WM_KEYDOWN/WM_CHAR pairing behind <c>Window.PreviewKeyDown</c>'s swallow semantics:
/// TranslateMessage queues the keystroke's char before the keydown is dispatched, so a
/// swallowed keydown must also drop that queued char (observed live: the Settings showcase's
/// "/" hotkey typed a slash into the search box it had just focused).
/// </summary>
public class CharSwallowLatchTests
{
    [Fact]
    public void SwallowedKeydown_DropsTheFollowingChar_Once()
    {
        var latch = new CharSwallowLatch();

        latch.OnKeyDown();
        latch.OnKeyDownSwallowed();

        Assert.True(latch.OnChar());
        Assert.False(latch.OnChar()); // only the paired char, never the next one
    }

    [Fact]
    public void UnswallowedKeydown_LetsItsCharThrough()
    {
        var latch = new CharSwallowLatch();

        latch.OnKeyDown();

        Assert.False(latch.OnChar());
    }

    [Fact]
    public void SwallowedKeyWithNoChar_CannotEatTheNextKeystrokesChar()
    {
        var latch = new CharSwallowLatch();

        // An arrow key gets swallowed but produces no WM_CHAR…
        latch.OnKeyDown();
        latch.OnKeyDownSwallowed();

        // …then the user types a letter: the new keydown must clear the stale suppression.
        latch.OnKeyDown();

        Assert.False(latch.OnChar());
    }

    [Fact]
    public void KeyRepeat_SwallowsEveryRepeatChar()
    {
        var latch = new CharSwallowLatch();

        for (int i = 0; i < 3; i++)
        {
            latch.OnKeyDown();
            latch.OnKeyDownSwallowed();
            Assert.True(latch.OnChar());
        }
    }
}

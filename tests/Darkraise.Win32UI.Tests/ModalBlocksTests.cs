using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class ModalBlocksTests
{
    // Fake handles, distinct per test: the registry is process-wide and the tests run in parallel with other classes.
    private static int s_nextHandle = 0x7100_0000;

    public ModalBlocksTests() => ThemeManager.Initialize();

    private static IntPtr NewHandle() => Interlocked.Increment(ref s_nextHandle);

    [Fact]
    public void Sibling_dialogs_keep_their_window_blocked_until_the_last_closes()
    {
        var window = new Window();
        var handle = NewHandle();
        var first = new WindowDialog();
        var second = new WindowDialog();
        ModalBlocks.Block(window, handle, first);
        ModalBlocks.Block(window, handle, second);

        Assert.False(ModalBlocks.Release(window, handle, first));
        Assert.True(ModalBlocks.IsBlocked(handle));
        Assert.Same(second, window.BlockingDialog);
        Assert.Equal((Action)second.FlashAttention, window.BlockedInteractionHandler);

        Assert.True(ModalBlocks.Release(window, handle, second));
        Assert.False(ModalBlocks.IsBlocked(handle));
        Assert.Null(window.BlockingDialog);
        Assert.Null(window.BlockedInteractionHandler);
    }

    [Fact]
    public void Closing_the_newest_hands_the_window_back_to_the_older_dialog()
    {
        var window = new Window();
        var handle = NewHandle();
        var first = new WindowDialog();
        var second = new WindowDialog();
        ModalBlocks.Block(window, handle, first);
        ModalBlocks.Block(window, handle, second);

        Assert.False(ModalBlocks.Release(window, handle, second));
        Assert.Same(first, window.BlockingDialog);
        Assert.Equal((Action)first.FlashAttention, window.BlockedInteractionHandler);

        Assert.True(ModalBlocks.Release(window, handle, first));
        Assert.Null(window.BlockingDialog);
    }

    [Fact]
    public void A_bare_handle_counts_its_blockers_too()
    {
        var handle = NewHandle();
        var first = new WindowDialog();
        var second = new WindowDialog();
        ModalBlocks.Block(null, handle, first);
        ModalBlocks.Block(null, handle, second);

        Assert.False(ModalBlocks.Release(null, handle, first));
        Assert.Same(second, ModalBlocks.Top(handle));
        Assert.True(ModalBlocks.Release(null, handle, second));
        Assert.Null(ModalBlocks.Top(handle));
    }

    [Fact]
    public void A_dialog_released_twice_leaves_the_other_blocker_in_place()
    {
        var window = new Window();
        var handle = NewHandle();
        var first = new WindowDialog();
        var second = new WindowDialog();
        ModalBlocks.Block(window, handle, first);
        ModalBlocks.Block(window, handle, second);

        Assert.False(ModalBlocks.Release(window, handle, first));
        Assert.False(ModalBlocks.Release(window, handle, first));
        Assert.Same(second, window.BlockingDialog);

        Assert.True(ModalBlocks.Release(window, handle, second));
    }
}

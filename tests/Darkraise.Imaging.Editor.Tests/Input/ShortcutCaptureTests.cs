using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

/// <summary>
/// The trap FR-UI-11's rebinding walks straight into. <see cref="ShortcutManager.Process"/> has no modal
/// guard, so a chord pressed while the Preferences dialog is open still reaches the dispatcher — which
/// means a "press the new chord" capture field would RUN the chord it is trying to record.
///
/// <para>
/// <b>Every test here uses Ctrl+Z, and that is not incidental.</b> Only bindings carrying
/// <see cref="ShortcutScope.TextEditSuppressed"/> are silenced by a focused text box, and
/// <c>ShortcutScope.Global</c> does not carry it — <c>Ctrl+Z</c>, <c>Ctrl+H</c> and their siblings are
/// Global. A test written with a tool chord like <c>B</c> would pass whether or not the suspension was
/// ever implemented, because <c>TextInputFocus.ConsumesTypedCharacters</c> already suppresses that one
/// the moment a <c>TextBox</c> has focus. Ctrl+Z is the chord that would undo the user's document while
/// they rebind Undo.
/// </para>
/// </summary>
public sealed class ShortcutCaptureTests
{
    private sealed record Harness(ShortcutManager Manager, List<CommandId> Invoked);

    /// <param name="textFocused">
    /// Deliberately settable, and true in the tests that matter: the capture field IS a focused text box,
    /// so a suspension that only worked with focus elsewhere would not work where it is needed.
    /// </param>
    private static Harness NewManager(bool textFocused = true)
    {
        var invoked = new List<CommandId>();
        var dispatcher = new CommandDispatcher();
        dispatcher.Register(
            CommandId.Undo,
            () =>
            {
                invoked.Add(CommandId.Undo);
                return Task.CompletedTask;
            }
        );
        dispatcher.Register(
            CommandId.ToolBrush,
            () =>
            {
                invoked.Add(CommandId.ToolBrush);
                return Task.CompletedTask;
            }
        );
        return new Harness(new ShortcutManager(dispatcher, () => textFocused), invoked);
    }

    /// <summary>
    /// The positive control for the whole file: without it, every assertion below would also pass
    /// against a manager that never dispatched Ctrl+Z at all.
    /// </summary>
    [Fact]
    public void WithoutCapture_AGlobalChordStillFires_EvenWithATextBoxFocused()
    {
        var h = NewManager(textFocused: true);

        Assert.True(h.Manager.Process(KeyChord.Parse("Ctrl+Z")));
        Assert.Equal([CommandId.Undo], h.Invoked);
    }

    [Fact]
    public void DuringCapture_AGlobalChordIsNotDispatched()
    {
        var h = NewManager();

        using (h.Manager.SuspendForCapture())
        {
            Assert.False(h.Manager.Process(KeyChord.Parse("Ctrl+Z")));
        }

        Assert.Empty(h.Invoked);
    }

    [Fact]
    public void AfterCapture_TheSameChordFiresAgain()
    {
        var h = NewManager();

        h.Manager.SuspendForCapture().Dispose();

        Assert.True(h.Manager.Process(KeyChord.Parse("Ctrl+Z")));
        Assert.Equal([CommandId.Undo], h.Invoked);
    }

    /// <summary>
    /// A dialog closed mid-capture disposes the page, which disposes the suspension — and a page that
    /// managed to dispose it twice must not leave the application with no shortcuts at all. Idempotent
    /// rather than counted for that reason: the failure mode of getting this wrong is a dead keyboard.
    /// </summary>
    [Fact]
    public void DisposingTheSuspensionTwice_DoesNotLeaveShortcutsDead()
    {
        var h = NewManager();
        var capture = h.Manager.SuspendForCapture();

        capture.Dispose();
        capture.Dispose();

        Assert.True(h.Manager.Process(KeyChord.Parse("Ctrl+Z")));
        Assert.Equal([CommandId.Undo], h.Invoked);
    }

    /// <summary>
    /// Two captures cannot overlap in the shipped page, but a nested one must not be released early by
    /// the inner scope: shortcuts come back when the LAST one ends.
    /// </summary>
    [Fact]
    public void NestedCaptures_RestoreOnlyWhenTheLastOneEnds()
    {
        var h = NewManager();

        var outer = h.Manager.SuspendForCapture();
        var inner = h.Manager.SuspendForCapture();
        inner.Dispose();

        Assert.False(h.Manager.Process(KeyChord.Parse("Ctrl+Z")));

        outer.Dispose();
        Assert.True(h.Manager.Process(KeyChord.Parse("Ctrl+Z")));
    }

    /// <summary>
    /// Suspension covers the tool chords too, not only the Global ones. Asserted with focus elsewhere so
    /// the text-box suppression cannot answer for it.
    /// </summary>
    [Fact]
    public void DuringCapture_AToolChordIsAlsoSuppressed()
    {
        var h = NewManager(textFocused: false);

        using (h.Manager.SuspendForCapture())
        {
            Assert.False(h.Manager.Process(KeyChord.Parse("B")));
        }

        Assert.True(h.Manager.Process(KeyChord.Parse("B")));
        Assert.Equal([CommandId.ToolBrush], h.Invoked);
    }
}

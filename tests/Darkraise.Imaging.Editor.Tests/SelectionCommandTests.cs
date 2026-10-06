using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Every assertion here drives <see cref="CommandDispatcher"/> rather than the port, because the defect
/// this task exists to prevent is a MISSING REGISTRATION, not a wrong handler body. ShortcutManager
/// gates each keypress on CanExecute (Input/ShortcutManager.cs:53), so an unregistered id is a dead key
/// that still looks correct in the shortcut table and in the menu — the defect v0.4 shipped across its
/// whole layer feature and v0.5 shipped twice. A test that called the port directly would pass with
/// nothing registered at all.
/// </summary>
public sealed class SelectionCommandTests
{
    private static (
        CommandDispatcher Dispatcher,
        FakeSelectionPort Port,
        List<string> Reported
    ) NewRegistrar(bool withDocument = true)
    {
        var port = new FakeSelectionPort();
        var dispatcher = new CommandDispatcher();
        var reported = new List<string>();
        var registrar = new SelectionCommandRegistrar(
            dispatcher,
            () => withDocument ? port : null,
            reported.Add,
            toggleExtras: () => { },
            canPerspective: () => true
        );
        registrar.Attach();
        return (dispatcher, port, reported);
    }

    [Fact]
    public void DistortGreysWhenTheTargetCannotTakePerspective()
    {
        var dispatcher = new CommandDispatcher();
        new SelectionCommandRegistrar(
            dispatcher,
            () => new FakeSelectionPort(),
            _ => { },
            () => { },
            beginFreeTransform: null,
            beginDistort: () => { },
            beginPerspective: () => { },
            canPerspective: () => false
        ).Attach();

        Assert.False(dispatcher.CanExecute(CommandId.Distort));
        Assert.False(dispatcher.CanExecute(CommandId.Perspective));
    }

    [Theory]
    [InlineData(CommandId.SelectAll, "SelectAll")]
    [InlineData(CommandId.Deselect, "Deselect")]
    [InlineData(CommandId.ReselectLast, "Reselect")]
    [InlineData(CommandId.InvertSelection, "Invert")]
    public async Task EachGlobalCommandIsRegisteredAndReachesThePort(CommandId id, string expected)
    {
        var (dispatcher, port, _) = NewRegistrar();

        Assert.True(dispatcher.CanExecute(id));
        await dispatcher.InvokeAsync(id);

        Assert.Equal(expected, Assert.Single(port.Globals));
    }

    [Fact]
    public async Task ARefusalIsReportedRatherThanThrown()
    {
        var (dispatcher, port, reported) = NewRegistrar();
        port.NextRefusal = "No stored selection to reselect.";

        await dispatcher.InvokeAsync(CommandId.ReselectLast);

        Assert.Equal("No stored selection to reselect.", Assert.Single(reported));
    }

    /// <summary>
    /// The welcome screen's honest state. Every one of these six rows used to render ENABLED with
    /// nothing open and answer a click with "Open a picture first.", because the registrar carried no
    /// predicate at all — omitted to keep the registration walk below green while it still asked
    /// CanExecute.
    ///
    /// <para>
    /// Greying rather than reporting, on the principle settled for Image ▸ Canvas Size…: GREYING IS
    /// RIGHT FOR STATE THE PERSON CAN ALREADY SEE, REPORTING IS RIGHT FOR STATE THEY CANNOT. "No picture
    /// is open" is self-evident from the window. "The clipboard is empty" is not, which is why Edit ▸
    /// Paste greys on content while Cut and Copy still report — those rows are deliberately untouched.
    /// </para>
    /// </summary>
    [Fact]
    public void WithNoDocumentOpenEveryRowGreysWhileStayingRegistered()
    {
        var (dispatcher, _, _) = NewRegistrar(withDocument: false);

        foreach (var id in SelectionCommandRegistrar.Registered)
        {
            Assert.True(
                dispatcher.IsRegistered(id),
                $"{id} lost its registration, which is a dead row"
            );
            Assert.False(
                dispatcher.CanExecute(id),
                $"{id} renders ENABLED with no picture open, and answers a click by explaining a state "
                    + "the window already shows"
            );
        }
    }

    /// <summary>
    /// The positive control for the greying above: the same six ids, the same dispatcher, one document.
    /// Without this arm a predicate hard-wired to false would satisfy that test completely.
    /// </summary>
    [Fact]
    public void WithADocumentOpenEveryRowIsLive()
    {
        var (dispatcher, _, _) = NewRegistrar();

        foreach (var id in SelectionCommandRegistrar.Registered)
            Assert.True(dispatcher.CanExecute(id), $"{id} greys with a picture open");
    }

    /// <summary>
    /// Reports NOTHING, where it used to say "Open a picture first." The predicate is the authority
    /// now — <c>ShortcutManager.Process</c> refuses the chord and <c>CommandDispatcher.InvokeAsync</c>
    /// re-checks before the handler — so a person cannot reach the refusal to be told about it, and a
    /// status line that spoke here would be reporting on a row they can see is greyed. Mirrors
    /// <c>DocumentCommandRegistrar.ShowCanvasSizeAsync</c>, which keeps its own guard silent behind its
    /// own predicate.
    /// </summary>
    [Fact]
    public async Task WithNoDocumentOpenInvokingSaysNothingAndTouchesNothing()
    {
        var (dispatcher, port, reported) = NewRegistrar(withDocument: false);

        await dispatcher.InvokeAsync(CommandId.SelectAll);

        Assert.Empty(reported);
        Assert.Empty(port.Globals);
    }

    /// <summary>
    /// Extras are canvas chrome rather than document state, so this is the one of the six whose greying
    /// is a judgement rather than a mechanical consequence: with no picture open there is no canvas to
    /// hide the ants over, and the row silently did nothing at all — not even reporting, as the other
    /// five did.
    /// </summary>
    [Fact]
    public async Task WithNoDocumentOpenToggleExtrasNeitherRunsNorFlipsTheFlag()
    {
        var dispatcher = new CommandDispatcher();
        var visible = true;
        new SelectionCommandRegistrar(
            dispatcher,
            () => null,
            _ => { },
            toggleExtras: () => visible = !visible
        ).Attach();

        Assert.False(dispatcher.CanExecute(CommandId.ToggleExtras));
        await dispatcher.InvokeAsync(CommandId.ToggleExtras);

        Assert.True(visible);
    }

    /// <summary>
    /// Asks <see cref="CommandDispatcher.IsRegistered"/>, not <see cref="CommandDispatcher.CanExecute"/>.
    /// The defect this walk guards is a MISSING REGISTRATION; an unmet precondition is a different thing
    /// and a legitimate one. Asking CanExecute here made this test forbid every predicate in this
    /// registrar, which is why all six rows below rendered enabled on a welcome screen with nothing open
    /// — the predicate was left out to keep this assertion green.
    /// <c>DocumentCommandTests</c>' copy of this walk was corrected the same way, for the same reason.
    /// </summary>
    [Fact]
    public void EveryIdTheRegistrarClaimsIsActuallyRegistered()
    {
        var (dispatcher, _, _) = NewRegistrar();

        foreach (var id in SelectionCommandRegistrar.Registered)
            Assert.True(
                dispatcher.IsRegistered(id),
                $"{id} is listed as registered but nothing holds it — a dead key and a dead menu row"
            );
    }

    [Fact]
    public void EveryChordBoundToASelectionCommandResolvesToARegisteredId()
    {
        var (dispatcher, _, _) = NewRegistrar();
        CommandId[] bound =
        [
            CommandId.SelectAll,
            CommandId.Deselect,
            CommandId.ReselectLast,
            CommandId.InvertSelection,
            CommandId.ToggleExtras,
        ];

        foreach (var id in bound)
        {
            Assert.Contains(ShortcutTable.Defaults, b => b.Command == id);
            Assert.True(dispatcher.IsRegistered(id), $"{id} has a chord but no registration");
        }
    }

    [Fact]
    public void ReselectHasTheChordFrSel04Names()
    {
        var binding = Assert.Single(
            ShortcutTable.Defaults,
            b => b.Command == CommandId.ReselectLast
        );

        Assert.Equal("Ctrl+Shift+D", KeyChordText.Format(binding.Chord));
    }

    [Fact]
    public async Task ToggleExtrasFlipsTheFlagAndIsRegistered()
    {
        var dispatcher = new CommandDispatcher();
        var visible = true;
        new SelectionCommandRegistrar(
            dispatcher,
            () => new FakeSelectionPort(),
            _ => { },
            toggleExtras: () => visible = !visible
        ).Attach();

        Assert.True(dispatcher.CanExecute(CommandId.ToggleExtras));
        await dispatcher.InvokeAsync(CommandId.ToggleExtras);

        Assert.False(visible);
    }

    [Fact]
    public void CropStaysDeliberatelyUnregistered()
    {
        var (dispatcher, _, _) = NewRegistrar();

        // Image > Crop is not the SELECTION registrar's to own — v0.13 registers it in
        // ShellWindowBuilder, beside Reveal All, because it is a canvas operation that happens to read
        // the selection rather than a selection operation. This registrar must still leave it alone.
        // IsRegistered, not CanExecute: "this registrar owns no such id" is the claim, and CanExecute
        // would also be satisfied by an id that IS owned and merely has an unmet precondition.
        Assert.False(dispatcher.IsRegistered(CommandId.Crop));
    }

    [Fact]
    public void AttachingTwiceDoesNotThrowOnTheDuplicateRegistration()
    {
        var dispatcher = new CommandDispatcher();
        var registrar = new SelectionCommandRegistrar(
            dispatcher,
            () => new FakeSelectionPort(),
            _ => { },
            toggleExtras: () => { },
            canPerspective: () => true
        );

        registrar.Attach();
        registrar.Attach();

        // CommandDispatcher.Register throws on a duplicate id (Input/CommandDispatcher.cs:11), and
        // ToolManager.Attach guards the same way for the same reason.
        Assert.True(dispatcher.IsRegistered(CommandId.SelectAll));
    }

    [Theory]
    [InlineData(CommandId.SelectAll)]
    [InlineData(CommandId.Deselect)]
    [InlineData(CommandId.ReselectLast)]
    [InlineData(CommandId.InvertSelection)]
    [InlineData(CommandId.FreeTransform)]
    [InlineData(CommandId.Distort)]
    [InlineData(CommandId.Perspective)]
    public void InQuickMask_TheRowGreys(CommandId id)
    {
        var dispatcher = new CommandDispatcher();
        bool quickMask = true;
        new SelectionCommandRegistrar(
            dispatcher,
            () => new FakeSelectionPort(),
            _ => { },
            () => { },
            beginFreeTransform: () => { },
            beginDistort: () => { },
            beginPerspective: () => { },
            canPerspective: () => true,
            isQuickMask: () => quickMask
        ).Attach();

        Assert.False(dispatcher.CanExecute(id));
        quickMask = false;
        Assert.True(dispatcher.CanExecute(id));
    }

    [Fact]
    public void InQuickMask_ExtrasStillToggle()
    {
        var dispatcher = new CommandDispatcher();
        new SelectionCommandRegistrar(
            dispatcher,
            () => new FakeSelectionPort(),
            _ => { },
            () => { },
            isQuickMask: () => true
        ).Attach();

        Assert.True(dispatcher.CanExecute(CommandId.ToggleExtras));
    }
}

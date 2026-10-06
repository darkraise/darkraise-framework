using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Registers the selection commands the menu bar and the shortcut table have been binding since the
/// shell was built, with nothing behind them.
///
/// <para>
/// <b>Why this type exists at all.</b> <c>Ctrl+A</c>, <c>Ctrl+D</c>, <c>Ctrl+Shift+I</c> and
/// <c>Ctrl+H</c> were bound in <see cref="ShortcutTable"/> and Select ▸ All/Deselect/Reselect/Inverse
/// were bound in <c>MenuBarBuilder</c>, while nothing anywhere called
/// <see cref="CommandDispatcher.Register"/> for any of them. <see cref="ShortcutManager.Process"/> gates
/// every keypress on <see cref="CommandDispatcher.CanExecute"/>, which is false for an unregistered id,
/// so all four chords were dead keys and all four menu rows were dead rows — correct-looking in the
/// shortcut table and in the menu, and doing nothing. That is the defect v0.4 shipped across its entire
/// layer feature and v0.5 shipped twice (<c>[</c>/<c>]</c>, then <c>X</c>/<c>D</c>). Every test over
/// this type drives the dispatcher rather than the port, so a missing Register fails a test instead of
/// being bypassed by one.
/// </para>
///
/// <para>
/// <b>Every id here greys with no picture open</b>, rather than rendering enabled and explaining itself
/// on click. The principle, settled for Image ▸ Canvas Size…: greying is right for state the person can
/// already SEE, reporting is right for state they cannot. An empty window says "no picture is open"
/// better than a status line can, while an empty clipboard is invisible — which is why Edit ▸ Paste
/// greys on content and Cut and Copy still report. The predicate was absent until v0.10b for one reason
/// worth recording: the walk in <c>SelectionCommandTests</c> that proves every id here is registered
/// asked <see cref="CommandDispatcher.CanExecute"/>, which any predicate makes false with nothing open,
/// so a test dictated the shipped behaviour. It asks
/// <see cref="CommandDispatcher.IsRegistered"/> now, which is what it always meant.
/// </para>
/// </summary>
public sealed class SelectionCommandRegistrar(
    CommandDispatcher dispatcher,
    Func<IDocumentSelectionPort?> getSelection,
    Action<string> report,
    Action toggleExtras,
    Action? beginFreeTransform = null,
    Action? beginDistort = null,
    Action? beginPerspective = null,
    Func<bool>? canPerspective = null,
    Func<bool>? isQuickMask = null
)
{
    /// <summary>
    /// Every id this type brings to life. The test that walks it is what turns "we meant to register
    /// these" into "these are registered".
    /// </summary>
    public static readonly CommandId[] Registered =
    [
        CommandId.SelectAll,
        CommandId.Deselect,
        CommandId.ReselectLast,
        CommandId.InvertSelection,
        CommandId.ToggleExtras,
        CommandId.FreeTransform,
        CommandId.Distort,
        CommandId.Perspective,
    ];

    public void Attach()
    {
        Bind(CommandId.SelectAll, p => p.SelectAllAsync());
        Bind(CommandId.Deselect, p => p.DeselectAsync());
        Bind(CommandId.ReselectLast, p => p.ReselectAsync());
        Bind(CommandId.InvertSelection, p => p.InvertAsync());

        // Extras are canvas chrome, not document state: FR-SEL-06's Ctrl+H hides the ants while the
        // selection itself stays active, which is true here precisely because this branch touches no port.
        // It greys with the other five all the same — there is no canvas to hide anything over, and this
        // was the row that did not even report, so with nothing open it silently did nothing at all.
        if (!dispatcher.IsRegistered(CommandId.ToggleExtras))
            dispatcher.Register(
                CommandId.ToggleExtras,
                () =>
                {
                    toggleExtras();
                    return Task.CompletedTask;
                },
                HasDocument
            );

        // Ctrl+T. Registered here rather than by ToolManager because Free Transform is NOT a rail tool:
        // FR-XFRM-05 gives it a chord and no slot, and it overrides whatever tool is selected instead of
        // replacing it. Only the no-document half of FreeTransformController.Begin's two refusals is a
        // predicate: "Select a layer to transform." stays a report, because which layer is targeted is
        // not something this registrar can see and not something the window states outright.
        if (!dispatcher.IsRegistered(CommandId.FreeTransform))
            dispatcher.Register(
                CommandId.FreeTransform,
                () =>
                {
                    beginFreeTransform?.Invoke();
                    return Task.CompletedTask;
                },
                Available
            );

        // The two quad modes grey rather than report, by the rule above: whether the selected layer can take
        // perspective is visible in the layers panel, and a refusal after the click would say what greying
        // already shows.
        bool CanPerspective() => Available() && (canPerspective?.Invoke() ?? false);
        if (!dispatcher.IsRegistered(CommandId.Distort))
            dispatcher.Register(
                CommandId.Distort,
                () =>
                {
                    beginDistort?.Invoke();
                    return Task.CompletedTask;
                },
                CanPerspective
            );
        if (!dispatcher.IsRegistered(CommandId.Perspective))
            dispatcher.Register(
                CommandId.Perspective,
                () =>
                {
                    beginPerspective?.Invoke();
                    return Task.CompletedTask;
                },
                CanPerspective
            );
    }

    public void Detach()
    {
        foreach (var id in Registered)
            dispatcher.Unregister(id);
    }

    /// <summary>
    /// "A picture is open." <see cref="IDocumentSurface.Selection"/> is non-nullable over a field, and
    /// the shell hands this type <c>Documents.Active?.Surface.Selection</c>, so a null getter result and
    /// an empty window are the same fact. Cheap deliberately: every menu refresh and every keypress
    /// through <c>ShortcutManager</c> re-evaluates it.
    /// </summary>
    private bool HasDocument() => getSelection() is not null;

    /// <summary>
    /// Quick Mask paints its own surface and leaves the live selection untouched until exit, so while it is
    /// on nothing here has a selection or a layer transform to act on (v0.34 D97). Greyed rather than
    /// reported: the overlay already shows why.
    /// </summary>
    private bool Available() => HasDocument() && !(isQuickMask?.Invoke() ?? false);

    /// <summary>
    /// Guarded the way ToolManager.Attach guards its own registrations (Tools/ToolManager.cs:78):
    /// CommandDispatcher.Register throws on a duplicate id, and a half-attached registrar would leave
    /// the ids it had already reached routing here while the rest stayed dead.
    /// </summary>
    private void Bind(CommandId id, Func<IDocumentSelectionPort, Task<SelectionResult>> operation)
    {
        if (dispatcher.IsRegistered(id))
            return;
        dispatcher.Register(id, () => RunAsync(operation), Available);
    }

    private async Task RunAsync(Func<IDocumentSelectionPort, Task<SelectionResult>> operation)
    {
        // Silent, not reported: the predicate on the registration is the authority, so neither the menu
        // row nor the chord can reach this with nothing open, and CommandDispatcher.InvokeAsync re-checks
        // it before calling in. Mirrors DocumentCommandRegistrar.ShowCanvasSizeAsync, which keeps the
        // same guard behind the same predicate.
        if (getSelection() is not { } port)
            return;
        if ((await operation(port)).RefusalReason is { } reason)
            report(reason);
    }
}

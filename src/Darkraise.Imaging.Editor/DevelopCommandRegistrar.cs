using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Registers Image ▸ Develop and its way back out (spec §1.4). Both ids are registered by the version
/// that introduces them, so neither the menu row nor the switcher segment ever ships bound to nothing —
/// the defect <c>LiveMenuRowsCheck</c> and <c>DeadCommandRatchetTests</c> exist to catch.
///
/// <para><b>Switching the view is all the first two do.</b> They write
/// <see cref="EditorDocument.ViewMode"/> and touch nothing else: no document closes, no history
/// entry is written and the dirty flag is left where it was. The develop SESSION — opening
/// <see cref="Ports.IDocumentDevelopPort"/> and previewing — belongs to the panel that the Develop view
/// hosts, not to the command that reveals it. The two that follow do reach the session, because what
/// they mean cannot be said in a view mode: before/after is the session's own comparison, and Edit in
/// Editor is the session's commit.</para>
///
/// <para><b>ViewMode is per workspace, never per shell</b>, so this registrar writes the ACTIVE
/// workspace's own and reads it back through the same getter. Two tabs may sit in different views and a
/// tab switch restores each document's own, which falls out of writing the document rather than the
/// window.</para>
///
/// <para>Both ids grey with nothing open, for the reason <see cref="SelectionCommandRegistrar"/> states
/// at length: greying is right for state the person can already see, and an empty window says "no
/// picture is open" better than a status line can.</para>
/// </summary>
/// <param name="onComparingChanged">
/// <see cref="DevelopSessionCoordinator.SetComparing"/>: tells the panel on screen whether the canvas is
/// showing the "before" picture, so the preset browser stops previewing while it is (spec §3.9). A
/// delegate rather than the coordinator itself, like the two lookups above — this registrar is built from
/// what it needs, not from the thing that happens to own it.
/// </param>
/// <param name="onCommittingChanged">
/// <see cref="DevelopSessionCoordinator.SetCommitting"/>: tells the panel on screen that a bake is
/// starting or has finished. Entering puts a standing hover preview back — a commit is reachable with
/// the pointer at rest on a preset row and would otherwise bake the preview — and then withholds hovering
/// until the bake is over, because the engine session refuses every preview while it is committing.
/// </param>
/// <param name="dispatcher">The dispatcher the Develop commands are registered on.</param>
/// <param name="getActiveWorkspace">Reads the active workspace's document, or null with nothing open.</param>
/// <param name="getSession">Reads a document's open develop session, or null when it has none.</param>
/// <param name="commit">Edit in Editor, which the Develop panel's button and Image ▸ Edit in Editor both run.</param>
/// <param name="invalidateOverlay">Repaints the canvas overlay after a change the canvas cannot see for itself.</param>
/// <param name="resetDevelop">Restores the open session's parameters to their defaults.</param>
/// <param name="toggleCrop">Turns the Develop view's crop overlay on or off.</param>
/// <param name="settleCompareCapture">
/// <see cref="DevelopSessionCoordinator.SettleCompareCaptureAsync"/>: ends a split or side-by-side capture that is
/// holding the session on Before for a moment of its own (spec §6.5), so the backslash toggle and Edit in Editor read
/// the person's compare mode. Null where nothing captures.
/// </param>
/// <param name="confirmLeave">Asked before Exit Develop and the Layers switch leave Develop (D133); false keeps the session. Null never asks.</param>
/// <param name="prepareEnter">
/// Run before Image ▸ Develop switches the view: releases whatever else holds the document (a live text edit or
/// transform) and answers whether the switch may go ahead. Null switches at once.
/// </param>
public sealed class DevelopCommandRegistrar(
    CommandDispatcher dispatcher,
    Func<EditorDocument?> getActiveWorkspace,
    Func<EditorDocument, IDocumentDevelopPort?> getSession,
    EditInEditorCommand commit,
    Action invalidateOverlay,
    Action<bool> onComparingChanged,
    Action<bool> onCommittingChanged,
    Action resetDevelop,
    Action toggleCrop,
    Func<Task>? settleCompareCapture = null,
    Func<EditorDocument, CancellationToken, Task<bool>>? confirmLeave = null,
    Func<EditorDocument, Task<bool>>? prepareEnter = null
)
{
    private bool _askingToLeave;

    /// <summary>
    /// Every id this type brings to life. The test that walks it is what turns "we meant to register
    /// these" into "these are registered".
    /// </summary>
    public static readonly CommandId[] Registered =
    [
        CommandId.EnterDevelop,
        CommandId.ExitDevelop,
        CommandId.ToggleDevelopCompare,
        CommandId.CommitDevelop,
        CommandId.ResetDevelop,
        CommandId.ToggleDevelopCrop,
        CommandId.ToggleClippingOverlay,
    ];

    public void Attach()
    {
        Bind(CommandId.EnterDevelop, DocumentViewMode.Develop);
        Bind(CommandId.ExitDevelop, DocumentViewMode.Layers);
        BindCompare();
        BindCommit();
        BindReset();
        BindToggleCrop();
        BindToggleClipping();
    }

    public void Detach()
    {
        foreach (var id in Registered)
            dispatcher.Unregister(id);
    }

    /// <summary>
    /// Guarded the way <see cref="SelectionCommandRegistrar"/> guards its own registrations:
    /// <see cref="CommandDispatcher.Register"/> throws on a duplicate id, and a half-attached registrar
    /// would leave the ids it had already reached routing here while the rest stayed dead.
    /// </summary>
    private void Bind(CommandId id, DocumentViewMode mode)
    {
        if (dispatcher.IsRegistered(id))
            return;
        dispatcher.Register(
            id,
            async () =>
            {
                // Silent, not reported: the predicate on the registration is the authority, and
                // CommandDispatcher.InvokeAsync re-checks it before calling in.
                if (getActiveWorkspace() is not { } workspace)
                    return;
                if (
                    mode == DocumentViewMode.Develop
                    && prepareEnter is not null
                    && !await prepareEnter(workspace).ConfigureAwait(true)
                )
                    return;
                if (mode == DocumentViewMode.Layers && confirmLeave is not null)
                {
                    if (_askingToLeave)
                        return;
                    _askingToLeave = true;
                    bool leave;
                    try
                    {
                        leave = await confirmLeave(workspace, CancellationToken.None).ConfigureAwait(true);
                    }
                    finally
                    {
                        _askingToLeave = false;
                    }
                    if (!leave)
                        return;
                }
                // Both questions await; a tab switch in that time means the document asked about is no
                // longer the one in front.
                if (ReferenceEquals(getActiveWorkspace(), workspace))
                    workspace.ViewMode = mode;
            },
            HasDocument
        );
    }

    /// <summary>
    /// Backslash (spec §2.2, §4.4). Unlike the two above this one reaches past the workspace to its open
    /// session, because what "before" means is the session's business and the view mode alone cannot
    /// say it.
    ///
    /// <para><b>The predicate is a SECOND, independent gate, and it is still the finer one.</b> Since
    /// v0.19 <see cref="ShortcutManager"/> does read <c>ShortcutScope.Develop</c> off the table row, so
    /// the chord no longer reaches this command outside the Develop view at all. This predicate is not
    /// therefore redundant: it also greys the command while the engine is still handing the session
    /// over — a stretch the shell already counts as Develop, because the view has switched — which is
    /// honest, since there is nothing yet to compare against. Keeping both means the menu row and the
    /// chord agree, and neither depends on the other being right.</para>
    ///
    /// <para><b>Invalidates AFTER the toggle completes</b>, not before: <c>SetCompareAsync</c> writes
    /// <see cref="IDocumentDevelopPort.CompareMode"/> only after its own await, so a repaint requested
    /// any earlier would still read the mode this press is replacing, and the canvas's compare badge
    /// would show what compare WAS rather than what it now is.</para>
    /// </summary>
    private void BindCompare()
    {
        if (dispatcher.IsRegistered(CommandId.ToggleDevelopCompare))
            return;
        dispatcher.Register(
            CommandId.ToggleDevelopCompare,
            async () =>
            {
                if (CurrentSession() is not { } port)
                    return;
                if (settleCompareCapture is not null)
                    await settleCompareCapture().ConfigureAwait(true);
                var next = port.CompareMode == DevelopCompareMode.Off ? DevelopCompareMode.Before : DevelopCompareMode.Off;
                // Suppression BRACKETS the toggle, in both directions, because SetCompareAsync awaits and
                // the message loop runs underneath it. A hover that posted inside that window would land
                // after the "before" picture on the way in — latest-wins, so the canvas would show the
                // preview under a badge reading Before — and on the way out would be withheld by the port
                // and left standing only in its Current, which is what the panel is rebuilt from on a tab
                // switch. Raising it first also puts a hover already standing back while the port will
                // still deliver it. Idempotent, so the two calls agree when the answer does not change.
                onComparingChanged(true);
                await port.SetCompareAsync(next).ConfigureAwait(true);
                onComparingChanged(next == DevelopCompareMode.Before);
                invalidateOverlay();
            },
            () => CurrentSession() is not null
        );
    }

    /// <summary>
    /// Edit in Editor (spec §4.5). Greyed on the same predicate backslash uses, and for the same reason:
    /// there is nothing to bake until the engine has actually handed the session over. The workspace is
    /// re-read inside the handler rather than captured, because <see cref="CommandDispatcher"/> re-checks
    /// the predicate and then calls in — and the active document is what the predicate answered about.
    ///
    /// <para><b>And greyed again while the bake runs.</b> A commit yields to the message loop, so a
    /// second press would otherwise reach the engine — which since v0.19 refuses it by THROWING
    /// (<see cref="EditInEditorCommand"/> says why that is worse than greying, not better). The command
    /// swallows a re-entry either way; this is what lets the person SEE that rather than press a
    /// live-looking row and have nothing happen.</para>
    ///
    /// <para><b>A commit IS reachable with the pointer at rest on a preset row</b> — checked rather than
    /// assumed, because <c>CommitAsync</c> bakes the LAST POSTED value and a hover preview is by
    /// definition one the session does not hold. There is no chord: <see cref="ShortcutTable"/> binds
    /// backslash and nothing else in <c>ShortcutScope.Develop</c>. The two routes that exist are the
    /// options bar's Edit in Editor button (beside the Layers | Develop switch, v0.32 D82) and Image ▸
    /// Edit in Editor, and BOTH are reachable from the keyboard without moving the pointer — <c>Button</c> is focusable and activates on Enter and Space, and the
    /// menu bar takes Alt/F10 keyboard focus. A pointer that does not move fires no
    /// <c>ListBox.HoveredIndexChanged</c>, so nothing else would ever take the preview back, and it would
    /// be baked into the base layer permanently. Hence the restore below, ahead of the bake.</para>
    ///
    /// <para>It runs even for a press the command goes on to swallow as a re-entry, and stays there: a
    /// preview abandoned by a commit that did not land is one pointer move from coming back, while one
    /// left standing through a commit that did is permanent.</para>
    ///
    /// <para><b>And hovering stays withheld for the whole bake</b>, bracketed the way the compare toggle
    /// brackets its own await. A raw bake takes seconds and the message loop runs underneath it, so the
    /// pointer can reach a row while the engine session is Committing — a state in which it REFUSES a
    /// preview by throwing, which the panel would show as a modal error, and the leave that followed would
    /// post a restore into a session the commit has since closed and raise a second one. Nothing else
    /// greys the panel during a bake: the sliders stay live, and only this keeps the browser from
    /// posting. The trailing call lifts it on a bake that did not land, where the view stays in Develop
    /// over a session the engine re-armed; on one that did, the panel is already gone and it is a no-op.</para>
    /// </summary>
    private void BindCommit()
    {
        if (dispatcher.IsRegistered(CommandId.CommitDevelop))
            return;
        dispatcher.Register(
            CommandId.CommitDevelop,
            async () =>
            {
                if (getActiveWorkspace() is not { } workspace || getSession(workspace) is not { } port)
                    return;
                // A capture holding Before would be what the bake reads first; the port turns compare off on its
                // way in, but the capture would then keep a frame of the developed picture as its "before".
                if (settleCompareCapture is not null)
                    await settleCompareCapture().ConfigureAwait(true);
                onCommittingChanged(true);
                try
                {
                    // CommandDispatcher.InvokeAsync carries no token of its own; the cancellation a
                    // person can actually reach is the tracker row's, which the command links below it.
                    await commit.ExecuteAsync(workspace, port, CancellationToken.None).ConfigureAwait(true);
                }
                finally
                {
                    onCommittingChanged(false);
                }
            },
            () =>
                getActiveWorkspace() is { ViewMode: DocumentViewMode.Develop } workspace
                && getSession(workspace) is not null
                && !commit.IsCommitting(workspace)
        );
    }

    /// <summary>R (spec §3.5): crop mode on and off, live only while a session is on screen and not baking.</summary>
    private void BindToggleCrop()
    {
        if (dispatcher.IsRegistered(CommandId.ToggleDevelopCrop))
            return;
        dispatcher.Register(
            CommandId.ToggleDevelopCrop,
            () =>
            {
                toggleCrop();
                return Task.CompletedTask;
            },
            () =>
                getActiveWorkspace() is { ViewMode: DocumentViewMode.Develop } workspace
                && getSession(workspace) is not null
                && !commit.IsCommitting(workspace)
        );
    }

    /// <summary>
    /// O (spec §7.4): the clipping overlay on the document on screen. A display toggle only, so it stays live while a
    /// commit bakes, unlike crop; DevelopSessionCoordinator carries the flag to the canvas.
    /// </summary>
    private void BindToggleClipping()
    {
        if (dispatcher.IsRegistered(CommandId.ToggleClippingOverlay))
            return;
        dispatcher.Register(
            CommandId.ToggleClippingOverlay,
            () =>
            {
                if (getActiveWorkspace() is { ViewMode: DocumentViewMode.Develop } workspace)
                {
                    workspace.ClippingOverlay = !workspace.ClippingOverlay;
                    invalidateOverlay();
                }
                return Task.CompletedTask;
            },
            () => CurrentSession() is not null
        );
    }

    private IDocumentDevelopPort? CurrentSession() =>
        getActiveWorkspace() is { ViewMode: DocumentViewMode.Develop } workspace ? getSession(workspace) : null;

    private bool HasDocument() => getActiveWorkspace() is not null;

    /// <summary>
    /// Develop's Reset, on the options bar since v0.32 (D82). Available exactly when Edit in Editor is:
    /// in Develop, over an open session, and not while a commit is baking — a reset posted into a session
    /// the engine is closing would raise an error for a press that looked harmless.
    /// </summary>
    private void BindReset()
    {
        if (dispatcher.IsRegistered(CommandId.ResetDevelop))
            return;
        dispatcher.Register(
            CommandId.ResetDevelop,
            () =>
            {
                resetDevelop();
                return Task.CompletedTask;
            },
            () =>
                getActiveWorkspace() is { ViewMode: DocumentViewMode.Develop } workspace
                && getSession(workspace) is not null
                && !commit.IsCommitting(workspace)
        );
    }
}

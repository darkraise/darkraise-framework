using System.ComponentModel;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// Projects <see cref="HistoryPanelViewModel"/> onto a framework <see cref="ListBox"/> (FR-UI-07): one
/// row per <see cref="HistoryRowModel"/>, in <see cref="HistoryPanelViewModel.Rows"/> order, with the
/// current row carried on the list's own selection and future (undone-past) rows dimmed. History has no
/// nesting, unlike layers, so <see cref="ListBox"/>'s flat Items/ItemTemplate pairing fits it better
/// than <see cref="TreeView"/>'s node graph — a row's position in <c>Rows</c> already IS its
/// <see cref="ListBox"/> item index, so no <see cref="TreeNode.Tag"/>-style bridge is needed to get from
/// a click back to a <see cref="HistoryRowModel"/>.
/// </summary>
public static class HistoryPanelView
{
    /// <summary>
    /// Builds the list, adds it to <paramref name="host"/>, and keeps it in sync with
    /// <paramref name="model"/> until the returned handle is disposed.
    /// </summary>
    public static IDisposable Attach(Panel host, HistoryPanelViewModel model)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(model);
        return new Attachment(host, model);
    }

    /// <summary>
    /// Test seam: bridges to <see cref="Attachment.ActivateForTest"/>. <paramref name="attachment"/> is
    /// typed <see cref="IDisposable"/> at the public boundary (the type <c>Attachment</c> is private and
    /// unnameable outside this class), so a caller outside <c>Darkfoto.App</c> cannot reach it directly
    /// even with <c>InternalsVisibleTo</c>; this cast can, since it runs inside the enclosing type of the
    /// private nested class it names.
    /// </summary>
    internal static void ActivateForTest(IDisposable attachment, int index) =>
        ((Attachment)attachment).ActivateForTest(index);

    internal static int ScrollRequestsForTest(IDisposable attachment) =>
        ((Attachment)attachment).ScrollRequests;

    private sealed class Attachment : IDisposable
    {
        private const string DiscardWarningTitle = "Discard later steps?";
        private const string DiscardWarningMessage =
            "Steps after this point will be discarded once you make a new edit from here. Continue?";

        private readonly Panel _host;
        private readonly HistoryPanelViewModel _model;
        private readonly ListBox _list;
        private bool _disposed;

        public Attachment(Panel host, HistoryPanelViewModel model)
        {
            _host = host;
            _model = model;
            _list = new ListBox
            {
                SelectionMode = ListSelectionMode.Single,
                ActivateOnClick = true,
                ItemTemplate = PaintRow,
            };
            _list.ItemActivated += OnItemActivated;
            _model.PropertyChanged += OnModelPropertyChanged;

            _host.Add(_list);
            Rebuild();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _model.PropertyChanged -= OnModelPropertyChanged;
            _list.ItemActivated -= OnItemActivated;
            // Detaches and disposes the list itself: ShellWindowBuilder re-Attaches on every active-
            // document change, and HistoryHost has no Layout (its ContainerControl.PerformLayout
            // fill-arranges every child), so leaving the old ListBox in host.Children would stack a
            // fresh one on top of it every time. Mirrors LayersPanelView's Dispose for the same reason.
            _host.Remove(_list);
        }

        private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(HistoryPanelViewModel.Rows))
                Rebuild();
        }

        /// <summary>
        /// Replaces every item wholesale rather than diffing, matching LayersPanelView.Rebuild:
        /// HistoryPanelViewModel already reprojects every row on each feed revision, so a delta mirror
        /// would only reconcile the same replace-all the model just resolved, for a list size that never
        /// needs it.
        /// </summary>
        private void Rebuild()
        {
            _list.Items.Clear();
            _list.Items.AddRange(_model.Rows.Select(r => r.DisplayName));
            _list.SelectedIndex = IndexOfCurrentRow();
            _list.RefreshItems();
            // The framework list does not scroll when SelectedIndex is set (ListBox.cs), so a long
            // history would put the current step below the fold after every undo, redo or new entry.
            _list.ScrollToSelected();
            ScrollRequests++;
        }

        internal int ScrollRequests { get; private set; }

        /// <summary>
        /// The current row's position in <see cref="HistoryPanelViewModel.Rows"/>, read off each row's
        /// own <see cref="HistoryRowModel.IsCurrent"/> flag rather than
        /// <see cref="HistoryPanelViewModel.CurrentRowIndex"/>. <see cref="Rebuild"/> runs synchronously
        /// and reentrantly from inside <see cref="HistoryPanelViewModel.Rebuild"/>'s own assignment to
        /// its <c>Rows</c> property (<c>ObservableObject.Set</c> raises <c>PropertyChanged</c>
        /// synchronously, and that method assigns <c>Rows</c> before <c>CurrentRowIndex</c>), so
        /// <c>CurrentRowIndex</c> still holds the PREVIOUS snapshot's value at the exact moment
        /// <see cref="Rebuild"/> runs off a <c>Rows</c> change — reading it there selects the wrong row.
        /// Every row's <c>IsCurrent</c> is already consistent with the <c>Rows</c> snapshot that carries
        /// it, so deriving the index from <c>Rows</c> itself can never be stale relative to what this
        /// method is about to render, regardless of when <c>CurrentRowIndex</c> catches up. Used at every
        /// call site that sets <see cref="ListBox.SelectedIndex"/> so none of them has to reason
        /// separately about whether it happens to run at a safe (non-reentrant) time.
        /// </summary>
        private int IndexOfCurrentRow() =>
            _model
                .Rows.Select((row, index) => (row, index))
                .FirstOrDefault(t => t.row.IsCurrent)
                .index;

        /// <summary>
        /// <see cref="ListBox.ActivateOnClick"/> already moved <see cref="ListBox.SelectedIndex"/> to
        /// the clicked row before this fires — that assignment happens inside the control's own
        /// <c>OnClick</c>, unconditionally, ahead of raising <see cref="ListBox.ItemActivated"/>. When
        /// this handler does not proceed (the warning is declined, or the jump itself fails), nothing
        /// publishes a new <see cref="HistoryPanelViewModel.Rows"/> snapshot, so <see cref="Rebuild"/>
        /// never runs to correct that optimistic selection. Both non-proceeding paths below reassert
        /// <see cref="ListBox.SelectedIndex"/> from <see cref="IndexOfCurrentRow"/> themselves, so the
        /// list never shows a row as current that the model never actually moved to.
        /// </summary>
        private void OnItemActivated(int index)
        {
            if (index < 0 || index >= _model.Rows.Count)
                return;
            var row = _model.Rows[index];

            // Doc 12: jumping alone never discards the redo tail — only a later edit from here would
            // (HistoryPanelViewModel.WouldDiscardLaterStates's own doc comment) — so WouldDiscardLaterStates
            // alone is not enough to gate the warning: it is true whenever a redo tail exists AT ALL,
            // regardless of which row was clicked, but a FORWARD click (index >= the current row's) can
            // only ever move toward that existing tail, never lose any of it — that is what redo-by-click
            // is for, and future rows are rendered clickable specifically to reach it. Only a genuine
            // BACKWARD jump (index < the current row's) sets up the state a later edit could actually
            // discard from, so only that direction warns. Warning on a forward click, or on re-clicking
            // the already-current row, would block or interrupt the exact gesture that discards nothing.
            if (
                index < IndexOfCurrentRow()
                && _model.WouldDiscardLaterStates
                && !ThemedDialogs.Confirm(DiscardWarningMessage, DiscardWarningTitle)
            )
            {
                _list.SelectedIndex = IndexOfCurrentRow();
                return;
            }

            _ = ActivateRowAsync(row);
        }

        private async Task ActivateRowAsync(HistoryRowModel row)
        {
            await _model.ActivateAsync(row, CancellationToken.None);
            // On success this repeats what Rebuild() (already run off the resulting Rows publish) just
            // set; on failure (LastFailure set, nothing published) it is the only thing that puts the
            // selection back on the row that is actually still current.
            _list.SelectedIndex = IndexOfCurrentRow();
        }

        /// <summary>
        /// Test seam: drives the click-activation path directly. <see cref="ListBox.ItemActivated"/>
        /// cannot be raised from outside <c>Darkraise.Win32UI</c> — C# restricts invoking an event to
        /// its declaring type, and that assembly grants <c>InternalsVisibleTo</c> only to its own test
        /// project, not to <c>Darkfoto.App.Tests</c>, so even its own internal
        /// <c>ListBox.ItemActivatedForTest</c> seam is unreachable from here. This reaches the same
        /// private handler a real click reaches, from inside <c>Darkfoto.App</c> instead, which does
        /// grant <c>Darkfoto.App.Tests</c> access. Only safe to call for an activation that will not
        /// warn: <see cref="ThemedDialogs.Confirm"/> is a real, blocking modal with no test seam of its
        /// own, so a caller that drives a warn-worthy activation through here would hang.
        /// </summary>
        internal void ActivateForTest(int index) => OnItemActivated(index);

        /// <summary>
        /// <see cref="ListBox.ItemTemplate"/> replaces the control's default text rendering entirely
        /// (its own doc comment), so the row's text has to be drawn here even though nothing about it
        /// varies per row except color and weight.
        /// </summary>
        private void PaintRow(IDrawingContext ctx, ListBoxItemContext itemContext)
        {
            if (itemContext.Index < 0 || itemContext.Index >= _model.Rows.Count)
                return;
            var row = _model.Rows[itemContext.Index];
            var tokens = itemContext.Tokens;
            var bounds = itemContext.Bounds;

            ThemeRenderer.Instance.DrawText(
                ctx,
                itemContext.Text,
                row.IsFuture ? tokens.ForegroundSubtle : itemContext.Foreground,
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height,
                tokens.FontSizeMd,
                row.IsCurrent ? tokens.FontWeightBold : tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
    }
}

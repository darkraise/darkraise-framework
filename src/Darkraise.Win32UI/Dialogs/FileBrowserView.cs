namespace Darkraise.Win32UI.Dialogs;

using System.Threading.Tasks;
using Darkraise;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Host-agnostic, themed file/folder browser built from Win32UI controls — a two-pane layout
/// (breadcrumb address bar + Up/New-folder/search on top, a Quick-access/This-PC nav pane on the
/// left, a filtered file list filling the rest, filename + filter + action buttons at the bottom).
/// Fills whatever container hosts it. Raises <see cref="Confirmed"/> with the chosen path or
/// <see cref="Cancelled"/>. All decision logic lives in <see cref="FileBrowserLogic"/>.
/// </summary>
internal sealed class FileBrowserView : ContainerControl
{
    private const int NavWidth = 170;

    private readonly FileBrowserMode _mode;

    // Save/Folder always pick exactly one destination, so a caller requesting multiSelect there is a
    // no-op rather than a thrown error — the ctor flag only ever takes effect in Open mode.
    private readonly bool _multiSelect;
    private readonly (string Label, string[] Patterns)[] _filters;
    private int _filterIndex;
    private string? _currentDir; // null = the drives ("This PC") view
    private string _search = "";
    private readonly List<FileEntry> _entries = [];

    private const int SearchDebounceMs = 200;

    // NOT readonly: DebounceDispatcher.DebounceAsync only clears its waiting-task field in a finally
    // that wraps the eventual callback, which sits AFTER the delay it awaits — so cancelling that delay
    // (see _searchCts below) throws out before the finally runs, and the dispatcher is left stalled:
    // every later Debounce() call sees the dead waiting-task and returns it without scheduling new work.
    // FlushSearch discards this instance whenever it interrupts a pending search, rather than risk
    // reusing one it may have just stalled.
    private DebounceDispatcher _searchDebounce = new(SearchDebounceMs);

    // NOT readonly: FlushSearch cancels this to drop a pending deferred run, and a cancelled source
    // can never be reused, so the flush replaces it rather than sharing one dead token for the
    // dialog's lifetime.
    private CancellationTokenSource _searchCts = new();

    private int _refreshCount;

    private ListBox _list = null!;
    private TextBox? _nameBox;

    /// <summary>The field a name or a path is typed in; none when choosing a folder.</summary>
    internal TextBox? NameBox => _nameBox;
    private TextBox _searchBox = null!; // assigned in Build, which the constructor always runs
    private BreadcrumbBar _breadcrumb = null!;
    private Panel _breadcrumbSlot = null!;
    private TextBox? _pathBox;
    private bool _editingPath;

    // Preview pane (right, responsive — hidden in the narrow overlay / folder mode).
    private Panel? _previewPane;
    private ImageView _previewImage = null!;
    private Icon _previewIcon = null!;
    private StackedFileGlyph _previewStack = null!; // multi-select's "several files" cue, behind _previewIcon
    private Label _pvName = null!,
        _pvType = null!,
        _pvSize = null!,
        _pvDate = null!;
    private int _previewGen;

    private StatusBar _statusBar = null!;
    private Panel _emptyOverlay = null!;
    private Icon _emptyIcon = null!;
    private Label _emptyLabel = null!;
    private bool _listingEmpty;

    // Inline "new folder" editor, Explorer's shape: a placeholder row inserted into the listing with
    // a themed text box opened over it through the shared editor host.
    private InlineEditorHost _newFolderHost = null!;
    private TextBox? _newFolderBox;
    private int _newFolderRow = -1; // >= 0 while an edit is open — the placeholder's row index
    private bool _newFolderCommitting;
    private Button _newFolderButton = null!;

    // Rename shares _newFolderHost (one inline editor at a time) but not the new-folder's fields —
    // a rename edits an existing row rather than inserting/removing a placeholder.
    private TextBox? _renameBox;
    private int _renameRow = -1; // >= 0 while a rename edit is open — the row being renamed
    private bool _renameCommitting;

    // Set by Cut on the item context menu (Copy clears it). Records WHICH paths were cut, not just
    // that a cut happened: the clipboard is a shared, external resource — switching to another app,
    // copying something else there, and coming back must not move whatever now happens to be on it.
    // A later Paste only moves when its clipboard payload still matches this set exactly.
    private HashSet<string>? _pendingMovePaths;

    // Left nav shortcuts (Quick access + drives), tracked so Refresh can mark the active one.
    private readonly List<NavItem> _navItems = [];
    private readonly List<string> _navPaths = [];
    private readonly IDriveProbe _driveProbe;
    private readonly Action<Action> _postToUi;

    // Drive probes in flight, by drive name, with every result handler waiting on each; touched only on the UI thread.
    private readonly Dictionary<string, List<Action<DriveFacts?>>> _probes = [];
    private readonly Func<IReadOnlyList<(string Label, string Path)>> _quickAccess;
    private Panel _navPane = null!;

    public string? Result { get; private set; }
    public event Action<string>? Confirmed;

    /// <summary>
    /// Fires alongside — never instead of — <see cref="Confirmed"/> on a view built with
    /// <c>multiSelect: true</c> (Open mode only): the multi-select branch of <see cref="Confirm"/> is
    /// the only path that raises this event, but activation (double-click/Enter on a row) and an
    /// address-bar path confirm still raise <see cref="Confirmed"/> even on a multiSelect view. Every
    /// host MUST subscribe to both, or a double-click/typed-path confirm on a multiSelect dialog hangs.
    /// </summary>
    public event Action<IReadOnlyList<string>>? ConfirmedMany;
    public event Action? Cancelled;

    public FileBrowserView(
        FileBrowserMode mode,
        string? filter,
        string? initialDir,
        string? defaultName,
        bool multiSelect = false
    )
        : this(mode, filter, initialDir, defaultName, multiSelect, SystemDriveProbe.Instance, MessageLoop.BeginInvoke) { }

    internal FileBrowserView(
        FileBrowserMode mode,
        string? filter,
        string? initialDir,
        string? defaultName,
        bool multiSelect,
        IDriveProbe driveProbe,
        Action<Action> postToUi,
        Func<IReadOnlyList<(string Label, string Path)>>? quickAccess = null
    )
    {
        _driveProbe = driveProbe;
        _postToUi = postToUi;
        _quickAccess = quickAccess ?? FileBrowserLogic.BuildQuickAccess;
        _mode = mode;
        _multiSelect = multiSelect && mode == FileBrowserMode.Open;
        _filters = FileBrowserLogic.ParseFilter(filter);
        _currentDir =
            initialDir is not null && Directory.Exists(initialDir) ? initialDir
            // Folder mode only: default to a nav shortcut (not the CWD) so the left-nav highlight
            // matches what's actually listed — see FileBrowserLogic.DefaultFolderModeDirectory. With no
            // shortcut it opens on This PC (null), which lists the drives without probing them on this thread.
            : mode == FileBrowserMode.Folder ? FileBrowserLogic.DefaultFolderModeDirectory(_quickAccess())
            : Directory.GetCurrentDirectory();
        Build(defaultName);
        Refresh();
    }

    public void FocusList() => _list.Focus();

    /// <summary>The dialog's default action (Enter). <see cref="Confirm"/> routes a pending inline
    /// edit to its own commit, so this stays correct while an inline editor is open.</summary>
    public void TriggerConfirm() => Confirm();

    /// <summary>Runs a keyboard-driven end of an inline edit, then hands focus back to the list.</summary>
    private void AfterKeyEdit(Action end)
    {
        end();
        ReturnFocusAfterEdit();
    }

    /// <summary>
    /// Hands keyboard focus back to the list after a keyboard-driven edit ends, so the row it selected
    /// is immediately reachable — the native EDIT that held OS focus has just been disposed, leaving
    /// nothing focused. A rejected commit keeps the editor open, so focus must stay in it. Deliberately
    /// NOT done on the scroll / blur / listing-rebuild paths: those end the edit precisely because the
    /// user moved focus or the listing elsewhere (e.g. into the search box), and pulling focus back
    /// would fight them.
    /// </summary>
    private void ReturnFocusAfterEdit()
    {
        if (!IsCreatingFolder && !_editingPath && !IsRenaming)
            _list.Focus();
    }

    // ── Build the layout (DockLayout child Add order is load-bearing) ──
    private void Build(string? defaultName)
    {
        var dock = new DockLayout();
        Layout = dock;

        // 1) Top bar — full width: [Up] (left), [New folder][search] (right), breadcrumb (fill).
        var topBar = BuildTopBar();
        dock.SetDockPosition(topBar, DockPosition.Top);
        Add(topBar);

        // 1a) Status bar — full width at the very bottom (docked before Left/Right so it spans wide).
        var statusBar = BuildStatusBar();
        dock.SetDockPosition(statusBar, DockPosition.Bottom);
        Add(statusBar);

        // 2) Left nav pane — full height below the top bar.
        var navPane = BuildNavPane();
        dock.SetDockPosition(navPane, DockPosition.Left);
        Add(navPane);

        // 2b) Right preview pane — full height; auto-hidden when narrow / folder mode (PerformLayout).
        if (_mode != FileBrowserMode.Folder)
        {
            _previewPane = BuildPreviewPane();
            dock.SetDockPosition(_previewPane, DockPosition.Right);
            Add(_previewPane);
        }

        // 3) Bottom rows (right of the nav pane). Button row is bottommost, so add it first.
        var buttonRow = BuildButtonRow();
        dock.SetDockPosition(buttonRow, DockPosition.Bottom);
        Add(buttonRow);

        if (_mode != FileBrowserMode.Folder)
        {
            var nameRow = BuildNameRow(defaultName);
            dock.SetDockPosition(nameRow, DockPosition.Bottom);
            Add(nameRow);
        }

        // 4) File list — fills the remaining centre region. Wrapped in a host panel (no Layout =>
        // both children fill) so the empty-state overlay can sit on top of the list.
        // No own border: the surrounding region hairlines already separate the list from the nav,
        // preview, top bar, and action area.
        _list = new ListBox
        {
            ItemHeight = Tokens.Cell,
            ShowBorder = false,
            SelectionMode = _multiSelect ? ListSelectionMode.Multiple : ListSelectionMode.One,
        };
        _list.Margin = new Margin(0, 4, 12, 4);
        _list.TypeAhead = true;
        _list.ItemTemplate = DrawEntry;
        _list.ItemActivated += Activate;
        _list.SelectionChanged += OnSelect;
        // The new-folder editor is pinned to one row rectangle, so anything that moves the rows
        // dismisses it — the list funnels every scroll path AND its own resize into this one event.
        _list.RowGeometryChanged += CancelNewFolder;
        _list.RowGeometryChanged += CancelRename;
        _newFolderHost = new InlineEditorHost(_list);
        _list.RowEditor = _newFolderHost; // painted by the list, from the list's own row geometry
        _list.ItemContextMenu = BuildItemContextMenu;
        _list.EmptyAreaContextMenu = BuildEmptyAreaContextMenu;

        var listHost = new Panel();
        listHost.Add(_list);
        listHost.Add(BuildEmptyOverlay());
        dock.SetDockPosition(listHost, DockPosition.Fill);
        Add(listHost);
    }

    /// <summary>True while the inline new-folder editor is open over its placeholder row.</summary>
    private bool IsCreatingFolder => _newFolderRow >= 0;

    /// <summary>True while the inline rename editor is open over an existing row.</summary>
    private bool IsRenaming => _renameRow >= 0;

    /// <summary>
    /// Starts an in-list new folder the way Explorer does: a placeholder row goes into the listing and
    /// a themed text box opens over it, seeded with the next free default name.
    /// </summary>
    private void BeginNewFolder()
    {
        if (_currentDir is null || IsCreatingFolder || IsRenaming || _editingPath)
            return; // no creating at the drives view; one pending row at a time; never behind the path box

        int row = _entries.Count > 0 && _entries[0].IsParent ? 1 : 0;
        string seed = FileBrowserLogic.NextNewFolderName(_currentDir);
        _entries.Insert(row, new FileEntry(seed, "", IsDir: true, IsDrive: false, IsParent: false) { IsPlaceholder = true });
        _list.Items.Insert(row, seed);

        // Starting a new folder discards any pending multi-selection — Explorer does the same when it
        // begins a rename/new-item edit — rather than trying to reindex a HashSet of raw indices around
        // the insertion above (Insert does not shift ListBox.SelectedIndices). SelectedIndices.Add is
        // needed in its own right too: SelectedIndex's setter only reconciles SelectedIndices in One
        // mode, so Multiple mode would otherwise leave the placeholder unhighlighted.
        _list.ClearMultiSelection();
        _list.SelectedIndices.Add(row);

        // Select and scroll the row into view BEFORE the edit becomes live: scrolling dismisses an open
        // editor (RowGeometryChanged), so doing it afterwards would cancel the edit being started.
        _list.SelectedIndex = row;
        _list.ScrollToSelected();

        _newFolderRow = row;
        UpdateEmptyOverlay(); // a row being typed into is content — the empty state must not show under it

        // HostSurfaceOverride: detached-host stamp (host-surface seam) — the box floats over a row on
        // the list's resolved host plate, attached by OwnerWindow only.
        _newFolderBox = new TextBox { Text = seed, HostSurfaceOverride = _list.HostSurface };
        _newFolderBox.Submitted += () => AfterKeyEdit(CommitNewFolder); // Enter
        _newFolderBox.Cancelled += () => AfterKeyEdit(CancelNewFolder); // Esc
        _newFolderBox.FocusLost += OnNewFolderBlur; // click-away commits, like Explorer
        _newFolderHost.Open(_newFolderBox, _list.RowContentRect(row));
    }

    private void CommitNewFolder()
    {
        if (!IsCreatingFolder || _newFolderCommitting)
            return;
        if (_currentDir is null)
        {
            CancelNewFolder();
            return;
        }
        var name = (_newFolderBox?.Text ?? "").Trim();
        if (name.Length == 0)
            name = FileBrowserLogic.NextNewFolderName(_currentDir); // empty box → sensible default
        if (!FileBrowserLogic.IsValidFolderName(name))
            return; // invalid — keep the editor open so the user can fix it

        _newFolderCommitting = true;
        try
        {
            Directory.CreateDirectory(Path.Combine(_currentDir, name));
            CancelNewFolder(); // close the editor and drop the placeholder before the listing rebuild
            Refresh();
            int idx = _entries.FindIndex(e => e.IsDir && !e.IsDrive && !e.IsParent && e.Name == name);
            if (idx >= 0)
            {
                _list.SelectedIndex = idx;
                // SelectedIndex's setter only reconciles SelectedIndices in One mode (mirrors the
                // SelectedIndices.Add in BeginNewFolder above) — without this the new row would be
                // focused but never highlighted, since paint reads SelectedIndices.
                if (_multiSelect)
                    _list.SelectedIndices.Add(idx);
            }
        }
        catch
        {
            // Permission / IO failure — keep the editor open.
        }
        finally
        {
            _newFolderCommitting = false;
        }
    }

    /// <summary>Closes the inline editor and removes its placeholder row, writing nothing.</summary>
    private void CancelNewFolder()
    {
        if (!IsCreatingFolder)
            return;

        int row = _newFolderRow;
        _newFolderRow = -1; // cleared first: disposing the editor's native EDIT can fire FocusLost
        _newFolderHost.Close();
        if (_newFolderBox is not null)
        {
            _newFolderBox.FocusLost -= OnNewFolderBlur;
            _newFolderBox.Dispose();
            _newFolderBox = null;
        }
        if (row < _entries.Count && _entries[row].IsPlaceholder)
        {
            _entries.RemoveAt(row);
            _list.Items.RemoveAt(row);
            _list.ClearMultiSelection(); // the removed row's index no longer names anything to reindex safely
            _list.SelectedIndex = -1; // a different entry occupies that index now
        }
        UpdateEmptyOverlay();
        _list.RefreshItems();
    }

    private void OnNewFolderBlur()
    {
        // Click-away commits (Explorer), but never the focus shuffle of opening the editor itself.
        if (IsCreatingFolder && !_newFolderHost.IsOpening && !_newFolderCommitting)
            CommitNewFolder();
    }

    private void UpdateEmptyOverlay() => _emptyOverlay.Visible = _listingEmpty && !IsCreatingFolder;

    // ── Keyboard shortcuts ──

    protected internal override bool OnKeyDown(int keyCode) =>
        base.OnKeyDown(keyCode) || HandleShortcut(keyCode, InputState.IsKeyDown(0x11)); // VK_CONTROL

    /// <summary>
    /// The context menus' verbs on their usual keys, plus Backspace (up one level) and Ctrl+F (search).
    /// Reached only by a key no focused control claimed: a text field keeps OS focus in its native
    /// EDIT, so Delete or Ctrl+C typed there never arrives. The row verbs also need the list itself
    /// focused, or they would act on its selection from the nav rail or a footer button.
    /// </summary>
    internal bool HandleShortcut(int keyCode, bool ctrl)
    {
        if (IsCreatingFolder || IsRenaming || _editingPath)
            return false;

        switch (keyCode)
        {
            case 0x73 when !ctrl: // F4
                BeginPathEdit();
                return true;
            case VirtualKeys.Back when !ctrl && _currentDir is not null:
                NavigateUp();
                return true;
            case 0x46 when ctrl: // F
                _searchBox.Focus();
                return true;
        }

        if (!_list.IsFocused || _currentDir is null)
            return false;

        if (keyCode == 0x56 && ctrl) // V
        {
            if (ResolvePasteSources().Length == 0)
                return false;
            PasteFromClipboard();
            return true;
        }

        var selection = SelectedEntryPaths();
        if (selection.Count == 0)
            return false;

        switch (keyCode)
        {
            case VirtualKeys.F2 when !ctrl && _list.SelectedIndices.Count == 1:
                BeginRename(_list.SelectedIndices.First());
                return IsRenaming;
            case VirtualKeys.Delete when !ctrl:
                DeleteSelection(selection);
                return true;
            case 0x58 when ctrl: // X
                CutSelection(selection);
                return true;
            case 0x43 when ctrl: // C
                CopySelection(selection);
                return true;
        }
        return false;
    }

    // ── Item context menu / file operations ──

    private ContextMenu? BuildItemContextMenu(int row)
    {
        if (row < 0 || row >= _entries.Count)
            return null;
        var entry = _entries[row];
        if (entry.IsParent || entry.IsDrive || entry.IsPlaceholder)
            return null; // "..", a drive, and a row being typed into are not operable targets

        var selection = SelectedEntryPaths();
        var menu = new ContextMenu();
        menu.Items.Add(Command("Rename", () => BeginRename(row), enabled: selection.Count <= 1));
        menu.Items.Add(Command("Delete", () => DeleteSelection(selection)));
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(Command("Cut", () => CutSelection(selection)));
        menu.Items.Add(Command("Copy", () => CopySelection(selection)));
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(Command("Copy path", () => CopyTextToClipboard(entry.FullPath)));
        menu.Items.Add(Command("Copy name", () => CopyTextToClipboard(entry.Name)));
        return menu;
    }

    /// <summary>
    /// The empty-space menu the user picked: New folder, Refresh, Paste — nothing else. New folder and
    /// Paste are meaningless at the drives view (<see cref="_currentDir"/> null), since there is no
    /// directory to create in or paste into; Paste is separately gated on the clipboard actually
    /// holding files.
    /// </summary>
    private ContextMenu BuildEmptyAreaContextMenu()
    {
        bool inDirectory = _currentDir is not null;
        var menu = new ContextMenu();
        menu.Items.Add(Command("New folder", BeginNewFolder, enabled: inDirectory));
        menu.Items.Add(Command("Refresh", Refresh));
        menu.Items.Add(Command("Paste", PasteFromClipboard, enabled: inDirectory && ResolvePasteSources().Length > 0));
        return menu;
    }

    /// <summary>Routed through <see cref="PasteSourcesOverrideForTest"/> so the empty-area menu's Paste
    /// enablement and dispatch are verifiable without touching the real system clipboard.</summary>
    private string[] ResolvePasteSources() => (PasteSourcesOverrideForTest ?? FileBrowserCommands.PasteSources)();

    private void PasteFromClipboard()
    {
        if (_currentDir is null)
            return;
        var sources = ResolvePasteSources();
        if (sources.Length == 0)
            return;

        bool move = _pendingMovePaths is { } cut && cut.SetEquals(sources);
        var result = FileBrowserCommands.Paste(_currentDir, sources, move);
        if (move && result.Success)
            _pendingMovePaths = null; // a cut is consumed by the paste that completes it
        if (!result.Success)
            ReportFileError(result.Error);
        Refresh(); // a partial paste still changed the listing
    }

    private static MenuItem Command(string text, Action run, bool enabled = true) =>
        new()
        {
            Text = text,
            IsEnabled = enabled,
            Command = new Darkraise.Mvvm.RelayCommand(run),
        };

    /// <summary>Every currently selected, non-parent, non-placeholder entry's full path.</summary>
    private List<string> SelectedEntryPaths()
    {
        var paths = new List<string>();
        foreach (var index in _list.SelectedIndices)
            if (index >= 0 && index < _entries.Count && !_entries[index].IsParent && !_entries[index].IsPlaceholder)
                paths.Add(_entries[index].FullPath);
        return paths;
    }

    // Cut and Copy write the same CF_HDROP payload; only _pendingMove distinguishes what a later
    // Paste does, because CF_HDROP alone carries no move/copy intent. Routed through
    // CopyToClipboardOverrideForTest (default: the real clipboard write) so this wiring is verifiable
    // without touching the real system clipboard.
    private void CutSelection(IReadOnlyList<string> paths)
    {
        if ((CopyToClipboardOverrideForTest ?? FileBrowserCommands.CopyToClipboard)(paths))
            _pendingMovePaths = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
    }

    private void CopySelection(IReadOnlyList<string> paths)
    {
        if ((CopyToClipboardOverrideForTest ?? FileBrowserCommands.CopyToClipboard)(paths))
            _pendingMovePaths = null;
    }

    private static void CopyTextToClipboard(string text) => Automation.Input.Clipboard.Text = text;

    private void DeleteSelection(List<string> paths)
    {
        if (paths.Count == 0)
            return;
        var message = paths.Count == 1 ? $"Delete \"{Path.GetFileName(paths[0])}\"?" : $"Delete these {paths.Count} items?";
        bool confirmed = ConfirmOverrideForTest?.Invoke(message, "Delete") ?? ThemedDialogs.Confirm(message, "Delete");
        if (!confirmed)
            return;

        var result = FileBrowserCommands.Delete(paths);
        if (!result.Success)
            ReportFileError(result.Error);
        Refresh(); // a partial delete still changed the listing
    }

    /// <summary>The shared error surface for every context-menu file operation — Delete, Rename, and
    /// Paste all report a failure through here, so a partial failure always looks the same to the user.
    /// Routes through <see cref="ErrorOverrideForTest"/> when set, else the real (blocking, native)
    /// <see cref="ThemedDialogs.Error"/>.</summary>
    private void ReportFileError(string? message)
    {
        var text = message ?? "The operation could not be completed.";
        const string title = "File operation failed";
        if (ErrorOverrideForTest is { } overrideAction)
            overrideAction(text, title);
        else
            ThemedDialogs.Error(text, title);
    }

    /// <summary>
    /// Starts an in-list rename over an existing row — the same shared <see cref="InlineEditorHost"/>
    /// the new-folder flow uses, seeded with the current name rather than a placeholder row (nothing is
    /// inserted or removed here: the row already exists).
    /// </summary>
    private void BeginRename(int row)
    {
        if (_currentDir is null || IsCreatingFolder || IsRenaming || _editingPath)
            return;
        if (row < 0 || row >= _entries.Count)
            return;
        var entry = _entries[row];
        if (entry.IsParent || entry.IsDrive || entry.IsPlaceholder)
            return;

        _list.ClearMultiSelection();
        _list.SelectedIndices.Add(row);
        // Select and scroll the row into view BEFORE the edit becomes live: scrolling dismisses an
        // open editor (RowGeometryChanged), so doing it afterwards would cancel the edit being started.
        _list.SelectedIndex = row;
        _list.ScrollToSelected();

        _renameRow = row;
        _renameBox = new TextBox { Text = entry.Name, HostSurfaceOverride = _list.HostSurface };
        _renameBox.Submitted += () => AfterKeyEdit(CommitRename);
        _renameBox.Cancelled += () => AfterKeyEdit(CancelRename);
        _renameBox.FocusLost += OnRenameBlur;
        _newFolderHost.Open(_renameBox, _list.RowContentRect(row));
    }

    private void CommitRename()
    {
        if (!IsRenaming || _renameCommitting)
            return;
        if (_renameRow >= _entries.Count)
        {
            CancelRename();
            return;
        }

        var entry = _entries[_renameRow];
        var name = (_renameBox?.Text ?? "").Trim();
        if (name.Length == 0 || name == entry.Name)
        {
            CancelRename(); // nothing typed, or typed back the same name — nothing to do
            return;
        }
        if (!FileBrowserLogic.IsValidFolderName(name))
            return; // invalid — keep the editor open so the user can fix it

        _renameCommitting = true;
        string? renamedPath;
        try
        {
            var result = FileBrowserCommands.Rename(entry.FullPath, name);
            if (!result.Success)
            {
                ReportFileError(result.Error);
                return; // keep the editor open so the user can fix or retry
            }
            renamedPath = result.Completed.Count > 0 ? result.Completed[0] : null;
        }
        finally
        {
            _renameCommitting = false;
        }

        CancelRename(); // close the editor before the listing rebuild, exactly as CommitNewFolder does
        Refresh();

        // Mirrors CommitNewFolder's own re-selection: without it, a successful rename leaves nothing
        // selected because Refresh() unconditionally clears the selection.
        if (renamedPath is not null)
        {
            int idx = _entries.FindIndex(e =>
                !e.IsParent && !e.IsPlaceholder && string.Equals(e.FullPath, renamedPath, StringComparison.OrdinalIgnoreCase)
            );
            if (idx >= 0)
            {
                _list.SelectedIndex = idx;
                if (_multiSelect)
                    _list.SelectedIndices.Add(idx);
            }
        }
    }

    /// <summary>Closes the inline rename editor, writing nothing.</summary>
    private void CancelRename()
    {
        if (!IsRenaming)
            return;

        _renameRow = -1; // cleared first: disposing the editor's native EDIT can fire FocusLost
        _newFolderHost.Close();
        if (_renameBox is not null)
        {
            _renameBox.FocusLost -= OnRenameBlur;
            _renameBox.Dispose();
            _renameBox = null;
        }
        _list.Invalidate();
    }

    private void OnRenameBlur()
    {
        // Click-away commits (Explorer), but never the focus shuffle of opening the editor itself.
        if (IsRenaming && !_newFolderHost.IsOpening && !_renameCommitting)
            CommitRename();
    }

    // ── Address-bar path editing ──

    /// <summary>
    /// Swaps the breadcrumb for a text field pre-filled with the current path, Explorer's
    /// click-the-empty-tail gesture. The breadcrumb is hidden rather than detached: the slot panel has
    /// no Layout, so both children are arranged to the same rect and visibility alone decides which one
    /// paints and hit-tests. That keeps the breadcrumb inside the tree, where window teardown still
    /// reaches it — a detached child is reached by nothing and has to be torn down by hand.
    /// </summary>
    private void BeginPathEdit()
    {
        if (_editingPath)
            return;
        CancelNewFolder(); // one inline editor at a time — the pending folder row yields to this one
        CancelRename();

        var box = new TextBox
        {
            Text = _currentDir ?? "", // null at the drives view: an empty box, prompted by the placeholder
            Placeholder = "This PC",
            SubmitOnEnter = true,
        };
        box.Submitted += () => AfterKeyEdit(CommitPathEdit);
        // Esc: TextBox.HandleEscapeKey lets a local Cancelled handler win before it forwards to
        // InputRouter.HandleEscape, so the key cancels this edit instead of closing the dialog around it.
        box.Cancelled += () => AfterKeyEdit(CancelPathEdit);
        box.FocusLost += OnPathEditBlur;

        _pathBox = box;
        _editingPath = true;
        _breadcrumb.Visible = false;
        _breadcrumbSlot.Add(box); // Add ends in PerformLayout, so the box inherits the breadcrumb's rect
        box.Focus();
    }

    /// <summary>
    /// The single restore path: Esc, focus loss, a successful submit, a listing rebuild and disposal all
    /// funnel here. Clears the flag before touching the box, because disposing its native EDIT can fire
    /// <see cref="TextBox.FocusLost"/> straight back into <see cref="OnPathEditBlur"/>.
    /// </summary>
    private void CancelPathEdit()
    {
        if (!_editingPath)
            return;

        _editingPath = false;
        var box = _pathBox;
        _pathBox = null;
        if (box is not null)
        {
            box.FocusLost -= OnPathEditBlur;
            _breadcrumbSlot.Remove(box); // the box is this view's alone, so Remove's DisposeTree is right
        }
        _breadcrumb.Visible = true;
        _breadcrumb.Invalidate();
    }

    /// <summary>
    /// Click-away reverts — the opposite of the new-folder row, which commits on blur. Acting on a
    /// half-typed path because focus moved would navigate somewhere the user never asked for, and
    /// unlike a folder name there is nothing to lose by discarding it.
    /// </summary>
    private void OnPathEditBlur() => CancelPathEdit();

    private void CommitPathEdit()
    {
        if (!_editingPath)
            return;

        var resolved = FileBrowserLogic.ResolvePathEdit(_mode, _currentDir, _pathBox?.Text);
        if (resolved.Kind == PathEditKind.Reject)
            return; // unresolvable — keep the editor open so the text can be fixed

        CancelPathEdit(); // close before any listing rebuild, exactly as CommitNewFolder does
        switch (resolved.Kind)
        {
            case PathEditKind.Navigate:
                NavigateTo(resolved.Path);
                break;
            case PathEditKind.Seed:
                NavigateTo(resolved.Path);
                if (_nameBox is not null)
                    _nameBox.Text = resolved.Name;
                break;
            case PathEditKind.Confirm:
                Result = resolved.Path; // set before raising, mirroring Activate
                Confirmed?.Invoke(resolved.Path);
                break;
        }
    }

    /// <summary>
    /// The inline editor is detached from the control tree (it floats over a row), so the tree's own
    /// disposal never reaches it — closing the dialog mid-edit would leave its native EDIT registered in
    /// <see cref="TextBox"/>'s static hwnd map, rooting the box and, through its handlers, this view.
    /// Cancelling writes nothing to disk and no-ops when no edit is open; it runs before the base
    /// teardown so the list it touches is still alive. The path box IS in the tree, so its own disposal
    /// is covered — cancelling it here only keeps the two editors' teardown symmetric and idempotent.
    /// </summary>
    protected override void OnDisposing()
    {
        CancelPathEdit();
        CancelNewFolder();
        CancelRename();
        _searchCts.Cancel();
        _searchCts.Dispose();
        base.OnDisposing();
    }

    private StatusBar BuildStatusBar() => _statusBar = new StatusBar();

    private Panel BuildEmptyOverlay()
    {
        // The overlay Panel is ArrangeFill'd over the list (covering its entire bounds), rendering on top
        // due to being added last. Without IsHitTestVisible=false, it intercepts all clicks, blocking the
        // ".." parent row. Children already opt out (IsHitTestVisible=false), but the Panel itself must too.
        _emptyOverlay = new Panel
        {
            Visible = false,
            Margin = new Margin(0, 4, 12, 4),
            IsHitTestVisible = false,
        };
        _emptyOverlay.Layout = new StackLayout(Orientation.Vertical, 8)
        {
            Align = StackAlign.Center,
            Justify = StackJustify.Center,
        };
        _emptyIcon = new Icon
        {
            Kind = IconKind.Inbox,
            IconSize = 40,
            Color = ThemeColor.Subtle,
            IsHitTestVisible = false,
        };
        _emptyLabel = new Label
        {
            Text = "",
            TextColor = ThemeColor.Muted,
            IsHitTestVisible = false,
        };
        _emptyOverlay.Add(_emptyIcon);
        _emptyOverlay.Add(_emptyLabel);
        return _emptyOverlay;
    }

    private Panel BuildTopBar()
    {
        var topBar = new Panel
        {
            Height = 46,
            Padding = new Padding(12, 8),
            Surface = SurfaceLevel.Header,
            BorderThickness = new BorderThickness(0, 0, 0, 1), // bottom hairline (Tokens.Border via override)
        };
        var topDock = new DockLayout();
        topBar.Layout = topDock;

        var upBtn = new Button
        {
            Icon = IconKind.ArrowUp,
            Variant = ButtonVariant.Outline,
            IconSize = 16f,
            Width = 34,
            Height = 30,
        };
        upBtn.Click += NavigateUp;
        topDock.SetDockPosition(upBtn, DockPosition.Left);
        topBar.Add(upBtn);

        var searchBox = new TextBox
        {
            Placeholder = "Search",
            Width = 160,
            ShowClearButton = true,
        };
        searchBox.TextChanged += s =>
        {
            // The query updates synchronously so the field and every seam stay current; only the
            // directory walk is deferred, so a fast typist triggers one listing rather than one per key.
            _search = s;
            // Clearing the field is not typing — a 200ms lag before the full listing returns reads as lag.
            if (s.Length == 0)
                FlushSearch();
            else
                QueueSearch();
        };
        searchBox.Submitted += FlushSearch; // Enter searches now rather than waiting out the delay
        // Esc in the search field cancels the picker, as Esc anywhere did under the old blocking pump.
        searchBox.Cancelled += () => Cancelled?.Invoke();
        _searchBox = searchBox;
        topDock.SetDockPosition(searchBox, DockPosition.Right);
        topBar.Add(searchBox);

        // The slot holds the breadcrumb and, while the path is edited, the path box in its
        // place (BeginPathEdit). Its padding keeps both clear of the Up button and the search
        // box without touching the chip's own 8px Pad.
        _breadcrumb = new BreadcrumbBar();
        _breadcrumb.SegmentClicked += NavigateTo;
        _breadcrumb.EditRequested += BeginPathEdit;
        _breadcrumbSlot = new Panel { Padding = new Padding(6, 0) };
        _breadcrumbSlot.Add(_breadcrumb);
        topDock.SetDockPosition(_breadcrumbSlot, DockPosition.Fill);
        topBar.Add(_breadcrumbSlot);

        return topBar;
    }

    private Panel BuildNavPane()
    {
        var pane = new Panel
        {
            Width = NavWidth,
            Padding = new Padding(8, 4),
            Surface = SurfaceLevel.Sidebar,
            BorderThickness = new BorderThickness(0, 0, 1, 0), // right hairline
            // A short, work-area-clamped window (high app zoom) would otherwise let the drive rows
            // paint over the status strip below the pane.
            Overflow = Overflow.Hidden,
        };
        var stack = new StackLayout(Orientation.Vertical, 2);
        pane.Layout = stack;

        void Section(string title) =>
            pane.Add(
                new Label
                {
                    Text = title,
                    TextColor = ThemeColor.Muted,
                    Margin = new Margin(6, 8, 6, 2),
                }
            );
        void Shortcut(IconKind icon, string label, string path, double? used = null)
        {
            var item = new NavItem(icon, label, used);
            item.Click += () => NavigateTo(path);
            pane.Add(item);
            _navItems.Add(item);
            _navPaths.Add(path);
        }

        Section("Quick access");
        foreach (var (label, path) in _quickAccess())
            Shortcut(IconKind.Folder, label, path);

        Section("This PC");
        foreach (var name in _driveProbe.Names())
        {
            Shortcut(IconKind.HardDrive, FileBrowserLogic.CheckingDriveLabel(name), name);
            var item = _navItems[^1];
            ProbeDrive(name, facts => ApplyDrive(item, name, facts));
        }

        _navPane = pane;
        return pane;
    }

    // A dead network share or an empty optical drive can hold a probe for many seconds, so each drive gets its own
    // thread rather than a pool thread, and the dialog opens with every drive listed as checking. A refresh while a
    // drive's probe is still in flight joins it instead of starting another thread that would hang the same way.
    private void ProbeDrive(string name, Action<DriveFacts?> apply)
    {
        if (_probes.TryGetValue(name, out var waiting))
        {
            waiting.Add(apply);
            return;
        }
        List<Action<DriveFacts?>> applies = [apply];
        _probes[name] = applies;
        Task.Factory.StartNew(
            () =>
            {
                DriveFacts? facts = null;
                bool answered = false;
                try
                {
                    facts = _driveProbe.Probe(name);
                    answered = true;
                }
                finally
                {
                    _postToUi(() =>
                    {
                        _probes.Remove(name);
                        if (answered)
                            foreach (var each in applies)
                                each(facts);
                    });
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );
    }

    private void ApplyDrive(NavItem item, string name, DriveFacts? facts)
    {
        var index = _navItems.IndexOf(item);
        if (IsDisposed || index < 0)
            return;
        if (facts is { Ready: true })
        {
            double? used = facts.Total is { } total && facts.Free is { } free ? FileBrowserLogic.UsedFraction(total, free) : null;
            item.Update(FileBrowserLogic.DriveLabel(name, facts.Label), used);
            return;
        }
        _navItems.RemoveAt(index);
        _navPaths.RemoveAt(index);
        _navPane.Remove(item);
        item.Dispose();
        MarkActiveNav();
    }

    private void MarkActiveNav()
    {
        int navSel = FileBrowserLogic.SelectedNavIndex(_currentDir, _navPaths);
        for (int i = 0; i < _navItems.Count; i++)
            _navItems[i].IsSelected = i == navSel;
    }

    private Panel BuildPreviewPane()
    {
        var pane = new Panel
        {
            Width = 240,
            Padding = new Padding(14, 10),
            BorderThickness = new BorderThickness(1, 0, 0, 0), // left hairline (base surface)
        };
        pane.Layout = new StackLayout(Orientation.Vertical, 6);

        // Hero: image OR a large type icon OR the multi-select stack (no Layout → children fill;
        // toggle Visible). Add order is paint order — _previewStack must precede _previewIcon so its
        // dimmed back copies sit BEHIND the single full-opacity icon when both are visible together.
        var hero = new Panel { Height = 170 };
        _previewImage = new ImageView { Visible = false, SizeMode = ImageSizeMode.ScaleDown };
        _previewStack = new StackedFileGlyph { Visible = false };
        _previewIcon = new Icon { IconSize = 72 };
        hero.Add(_previewImage);
        hero.Add(_previewStack);
        hero.Add(_previewIcon);
        pane.Add(hero);

        _pvName = new Label { Text = "", Wrap = true };
        _pvType = new Label
        {
            Text = "",
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
        };
        _pvSize = new Label
        {
            Text = "",
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
        };
        _pvDate = new Label
        {
            Text = "",
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
        };
        pane.Add(_pvName);
        pane.Add(_pvType);
        pane.Add(_pvSize);
        pane.Add(_pvDate);

        return pane;
    }

    private void UpdatePreview(FileEntry? entry)
    {
        if (_previewPane is null)
            return;
        int gen = ++_previewGen;

        // Undoes UpdatePreviewMulti's stack — the transition back from a multi-selection to this,
        // the single-entry path, must restore the single state exactly, not just add to it. A no-op
        // (and so byte-identical) whenever the pane was never in the multi state to begin with, since
        // Visible's setter short-circuits when the value does not change.
        _previewStack.Visible = false;

        _previewImage.ClearImage();
        _previewImage.Visible = false;
        _previewIcon.Visible = true;

        if (entry is not { } e || e.IsParent)
        {
            _pvName.Text = _pvType.Text = _pvSize.Text = _pvDate.Text = "";
            _previewIcon.Kind = IconKind.File;
            _previewIcon.ColorOverride = null; // let the Muted role win over any raw override left by the type branch below
            _previewIcon.Color = ThemeColor.Muted;
            return;
        }

        IconKind icon;
        Color color;
        string type;
        if (e.IsDrive)
        {
            (icon, color, type) = (IconKind.HardDrive, Tokens.Primary.Base, "Drive");
        }
        else if (e.IsDir)
        {
            (icon, color, type) = (IconKind.Folder, Tokens.Primary.Base, "Folder");
        }
        else
        {
            var cat = FileIconMap.CategoryFor(e.Name);
            (icon, color, type) = (FileIconMap.IconFor(cat), FileIconMap.ColorFor(cat, Tokens), cat.ToString());
        }
        _previewIcon.Kind = icon;
        _previewIcon.ColorOverride = color;
        _pvName.Text = e.Name;
        _pvType.Text = type;
        _pvSize.Text = e.Size is { } s ? FileBrowserLogic.FormatSize(s) : "";
        _pvDate.Text = e.Modified is { } m ? FileBrowserLogic.FormatModified(m) : "";

        // Image files: decode a thumbnail off-thread, marshal back, drop stale results by generation.
        if (!e.IsDir && !e.IsDrive && FileIconMap.CategoryFor(e.Name) == FileCategory.Image)
        {
            var path = e.FullPath;
            Task.Run(() =>
            {
                var decoded = ImageDecoder.Decode(path, 512);
                MessageLoop.BeginInvoke(() =>
                {
                    if (gen != _previewGen || decoded is not { } d)
                        return;
                    _previewImage.SetImage(d.Bgra, d.Width, d.Height);
                    _previewImage.Visible = true;
                    _previewIcon.Visible = false;
                });
            });
        }
    }

    /// <summary>
    /// The preview pane's multi-selection state — entered from <see cref="OnSelect"/> once the resolved
    /// count exceeds one, replacing the single-entry image/icon with the stacked glyph, a
    /// "N files selected" name, and the summed size of every counted file. <paramref name="files"/> must
    /// already be filtered to countable rows (see <see cref="IsCountableFile"/>) and contain more than
    /// one entry — the caller is the sole place that decides "multi" applies, so N = 1 never reaches
    /// this method (the "N files selected" wording would read wrong at N = 1).
    /// </summary>
    private void UpdatePreviewMulti(List<FileEntry> files)
    {
        if (_previewPane is null)
            return;
        ++_previewGen; // outruns any thumbnail decode still in flight from a prior single selection

        _previewImage.ClearImage();
        _previewImage.Visible = false;
        _previewIcon.Visible = true;
        _previewIcon.Kind = IconKind.File;
        _previewIcon.ColorOverride = null;
        _previewIcon.Color = ThemeColor.Muted;
        _previewStack.Visible = true;

        long total = 0;
        foreach (var f in files)
            total += f.Size ?? 0;

        _pvName.Text = $"{files.Count} files selected";
        _pvType.Text = "";
        _pvSize.Text = FileBrowserLogic.FormatSize(total);
        _pvDate.Text = "";
    }

    private Panel BuildNameRow(string? defaultName)
    {
        _nameBox = new TextBox { Placeholder = "File name", Text = defaultName ?? "" };
        // Enter here confirms the typed name and Esc cancels the picker; the hosting dialog nominates
        // no default button, so neither key is left to it.
        _nameBox.Submitted += Confirm;
        _nameBox.Cancelled += () => Cancelled?.Invoke();

        var filterCombo = new ComboBox { Width = 150, Margin = new Margin(8, 0, 0, 0) };
        foreach (var f in _filters)
            filterCombo.Items.Add(f.Label);
        filterCombo.SelectedIndex = 0;
        filterCombo.SelectionChanged += i =>
        {
            _filterIndex = i;
            Refresh();
        };

        var nameRow = new Panel
        {
            Height = 40,
            Padding = new Padding(12, 4),
            Surface = SurfaceLevel.Header,
            BorderThickness = new BorderThickness(0, 1, 0, 0), // top hairline above the action area
        };
        var nameDock = new DockLayout();
        nameRow.Layout = nameDock;
        nameDock.SetDockPosition(filterCombo, DockPosition.Right);
        nameRow.Add(filterCombo);
        nameDock.SetDockPosition(_nameBox, DockPosition.Fill);
        nameRow.Add(_nameBox);
        return nameRow;
    }

    private Panel BuildButtonRow()
    {
        string confirmText = _mode switch
        {
            FileBrowserMode.Save => "Save",
            FileBrowserMode.Folder => "Select folder",
            _ => "Open",
        };
        var confirm = new Button
        {
            Text = confirmText,
            Variant = ButtonVariant.Primary,
            Width = _mode == FileBrowserMode.Folder ? 130 : 90,
            Height = ThemeManager.Current.ControlHeight,
        };
        confirm.Click += Confirm;
        var cancel = new Button
        {
            Text = "Cancel",
            Variant = ButtonVariant.Secondary,
            Width = 90,
            Height = ThemeManager.Current.ControlHeight,
        };
        cancel.Click += () => Cancelled?.Invoke();

        _newFolderButton = new Button
        {
            Text = "New folder",
            Icon = IconKind.FolderPlus,
            Variant = ButtonVariant.Outline,
            IconSize = 15f,
            Height = ThemeManager.Current.ControlHeight,
        };
        _newFolderButton.Click += BeginNewFolder;

        var right = new Panel { Layout = new StackLayout(Orientation.Horizontal, 8) { Align = StackAlign.Center } };
        right.Add(cancel);
        right.Add(confirm);

        var row = new Panel
        {
            Height = 56,
            Padding = new Padding(12, 10),
            Surface = SurfaceLevel.Header,
        };
        // In Folder mode there is no name row above, so the action area's top hairline lives here.
        if (_mode == FileBrowserMode.Folder)
            row.BorderThickness = new BorderThickness(0, 1, 0, 0);
        // Wrap New folder in a centred stack too (mirrors the right cluster) — DockLayout stretches a
        // Left/Right child to the full row height and Control.ArrangeOverride discards a button's
        // explicit Height, so a bare docked button would render top-pinned and over-tall.
        var left = new Panel { Layout = new StackLayout(Orientation.Horizontal, 0) { Align = StackAlign.Center } };
        left.Add(_newFolderButton);

        var dock = new DockLayout();
        row.Layout = dock;
        dock.SetDockPosition(left, DockPosition.Left);
        row.Add(left);
        dock.SetDockPosition(right, DockPosition.Right);
        row.Add(right);
        return row;
    }

    // ── Drawing ── (the ListBox already paints the rounded selection/hover fill; the template
    // draws ONLY content — icon + name + trailing metadata.)
    private void DrawEntry(IDrawingContext ctx, ListBoxItemContext ictx)
    {
        if (ictx.Index < 0 || ictx.Index >= _entries.Count)
            return;
        var e = _entries[ictx.Index];
        var b = ictx.Bounds;
        var t = ictx.Tokens;
        const float iconSize = 18f;
        const float pad = 8f;
        float iconY = b.Y + (b.Height - iconSize) / 2f;

        IconKind icon;
        Color iconColor;
        if (e.IsParent)
        {
            icon = IconKind.CornerLeftUp;
            iconColor = t.ForegroundMuted;
        }
        else if (e.IsDrive)
        {
            icon = IconKind.HardDrive;
            iconColor = t.Primary.Base;
        }
        else if (e.IsDir)
        {
            icon = IconKind.Folder;
            iconColor = t.Primary.Base;
        }
        else
        {
            var cat = FileIconMap.CategoryFor(e.Name);
            icon = FileIconMap.IconFor(cat);
            iconColor = FileIconMap.ColorFor(cat, t);
        }
        // Selected rows paint the translucent SelectionFill tint, not a solid on-color fill, so
        // icon/name/meta keep their rest-state colors regardless of ictx.IsSelected.
        ListBoxItemContext.DrawIcon(ctx, icon, b.X + pad, iconY, iconSize, iconColor, 1.8f);

        var nameColor = ictx.Foreground;
        var metaColor = t.ForegroundMuted;

        // Trailing metadata (files only): size + modified date, drawn flush-right.
        float metaW = 0f;
        if (!e.IsDir && !e.IsDrive && !e.IsParent)
        {
            var parts = new List<string>(2);
            if (e.Size is { } sz)
                parts.Add(FileBrowserLogic.FormatSize(sz));
            if (e.Modified is { } md)
                parts.Add(FileBrowserLogic.FormatModified(md));
            if (parts.Count > 0)
            {
                var meta = string.Join("    ", parts);
                metaW = ThemeRenderer.MeasureText(meta, t.FontSizeSm, 400).Width;
                ctx.DrawText(
                    meta,
                    t.FontFamily,
                    t.FontSizeSm,
                    0,
                    metaColor,
                    b.Right - metaW - pad,
                    b.Y,
                    metaW + 2,
                    b.Height,
                    0,
                    1
                );
            }
        }

        float textX = b.X + pad + iconSize + 10;
        float nameW = b.Right - pad - metaW - 8 - textX;
        ctx.DrawText(e.Name, t.FontFamily, t.FontSizeMd, 0, nameColor, textX, b.Y, Math.Max(nameW, 0), b.Height, 0, 1);
    }

    // ── Listing ──
    private void QueueSearch() => _searchDebounce.Debounce(() => MessageLoop.BeginInvoke(RunQueuedRefresh), _searchCts.Token);

    // Posted from a thread-pool thread by the debounce; cancelling _searchCts cannot recall an
    // already-enqueued MessageLoop invoke, and the invoke queue is static and process-wide, so this
    // can still run after the view — and the dialog around it — has been disposed.
    private void RunQueuedRefresh()
    {
        if (!IsDisposed)
            Refresh();
    }

    private void FlushSearch()
    {
        _searchCts.Cancel();
        _searchCts.Dispose();
        _searchCts = new CancellationTokenSource();
        _searchDebounce = new DebounceDispatcher(SearchDebounceMs);
        Refresh();
    }

    private void Refresh()
    {
        _refreshCount++;
        CancelNewFolder(); // a rebuilt listing invalidates the pending row's position — discard the edit
        CancelRename(); // same reasoning — the renamed row's index is about to stop meaning anything
        CancelPathEdit(); // and the address the box is showing is about to stop being the current one
        _entries.Clear();
        var patterns = _filters.Length > 0 ? _filters[Math.Clamp(_filterIndex, 0, _filters.Length - 1)].Patterns : ["*.*"];

        if (_currentDir is null)
        {
            // This PC: every drive at once as checking, each filled in or removed as its own probe answers.
            int listing = _refreshCount;
            foreach (var name in _driveProbe.Names())
            {
                var checking = FileBrowserLogic.CheckingDriveLabel(name);
                _entries.Add(new FileEntry(checking, name, IsDir: true, IsDrive: true, IsParent: false));
                ProbeDrive(name, facts => ApplyListedDrive(listing, name, facts));
            }
        }
        else
        {
            _entries.Add(new FileEntry("..", _currentDir, IsDir: true, IsDrive: false, IsParent: true));
            // EnumerateFileSystemInfos carries Length/LastWriteTime from the find-data (no extra
            // stat) but interleaves files + dirs, so partition then sort each, dirs first. Collecting
            // into `dirs`/`files` and merging in `finally` (rather than after the loop, inside the
            // try) means a residual throw mid-enumeration still surfaces whatever was already
            // collected instead of discarding it — e.g. a drive root with hundreds of readable
            // children must not show "This folder is empty" just because one entry is inaccessible.
            var dirs = new List<FileEntry>();
            var files = new List<FileEntry>();
            try
            {
                var options = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    // The parameterless overload used previously defaults to EnumerationOptions.Compatible,
                    // which sets AttributesToSkip = 0 — unlike EnumerationOptions' own default of
                    // Hidden|System. Set it explicitly so hidden/system entries keep showing exactly as
                    // they did before.
                    AttributesToSkip = 0,
                };
                foreach (var info in new DirectoryInfo(_currentDir).EnumerateFileSystemInfos("*", options))
                {
                    if (info is DirectoryInfo di)
                    {
                        if (FileBrowserLogic.MatchesSearch(di.Name, _search))
                            dirs.Add(
                                new FileEntry(di.Name, di.FullName, IsDir: true, IsDrive: false, IsParent: false)
                                {
                                    Modified = di.LastWriteTime,
                                }
                            );
                    }
                    else if (info is FileInfo fi && _mode != FileBrowserMode.Folder)
                    {
                        if (FileBrowserLogic.MatchesFilter(fi.Name, patterns) && FileBrowserLogic.MatchesSearch(fi.Name, _search))
                            files.Add(
                                new FileEntry(fi.Name, fi.FullName, IsDir: false, IsDrive: false, IsParent: false)
                                {
                                    Size = fi.Length,
                                    Modified = fi.LastWriteTime,
                                }
                            );
                    }
                }
            }
            catch
            {
                // Residual error beyond IgnoreInaccessible's reach (e.g. removed media mid-listing):
                // whatever was already collected still merges below via `finally`.
            }
            finally
            {
                dirs.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
                files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
                _entries.AddRange(dirs);
                _entries.AddRange(files);
            }
        }

        _list.Items.Clear();
        foreach (var e in _entries)
            _list.Items.Add(e.Name);
        // A rebuilt listing invalidates every absolute index a multi-selection was holding — clearing
        // explicitly (SelectedIndex's setter alone only reconciles SelectedIndices in One mode)
        // stops a stale selection from surviving a navigation into a wholly different directory.
        _list.ClearMultiSelection();
        _list.SelectedIndex = -1;
        _list.ScrollToTop();
        _list.RefreshItems();

        UpdateListingStatus();

        _newFolderButton.Enabled = _currentDir is not null;
        MarkActiveNav();
        UpdatePreview(null);
        RebuildBreadcrumb();
    }

    // A probe answering after the listing was rebuilt (navigation, search, a new filter) finds no row of its own.
    private void ApplyListedDrive(int listing, string name, DriveFacts? facts)
    {
        if (IsDisposed || listing != _refreshCount)
            return;
        int index = _entries.FindIndex(entry => entry.IsDrive && entry.FullPath == name);
        if (index < 0)
            return;
        string? label = facts is { Ready: true } ? FileBrowserLogic.DriveLabel(name, facts.Label) : null;
        if (label is not null && FileBrowserLogic.MatchesSearch(label, _search))
        {
            _entries[index] = _entries[index] with { Name = label };
            _list.Items[index] = label;
        }
        else
        {
            _entries.RemoveAt(index);
            _list.Items.RemoveAt(index);
            // Selected rows at or past the removed one would now name a different drive.
            if (_list.SelectedIndex >= index || _list.SelectedIndices.Any(i => i >= index))
            {
                _list.ClearMultiSelection();
                _list.SelectedIndex = -1;
            }
        }
        _list.RefreshItems();
        UpdateListingStatus();
    }

    private void UpdateListingStatus()
    {
        // Status bar + empty-state overlay (count excludes the "..": parent entry).
        int count = _entries.Count(e => !e.IsParent);
        _statusBar.Message = count == 1 ? "1 item" : $"{count} items";
        _listingEmpty = count == 0;
        UpdateEmptyOverlay();
        if (_listingEmpty)
        {
            bool searching = _search.Length > 0;
            _emptyIcon.Kind = searching ? IconKind.Search : IconKind.Inbox;
            _emptyLabel.Text = searching ? "No items match your search" : "This folder is empty";
        }
    }

    private void RebuildBreadcrumb() => _breadcrumb.SetSegments(FileBrowserLogic.BuildBreadcrumb(_currentDir));

    // ── Navigation ──
    private void NavigateTo(string path)
    {
        _currentDir = string.IsNullOrEmpty(path) ? null : path;
        Refresh();
    }

    private void NavigateUp()
    {
        if (_currentDir is null)
            return; // already at the drives view
        var parent = Directory.GetParent(_currentDir.TrimEnd('\\', '/'));
        _currentDir = parent?.FullName; // null at a drive root → drives view
        Refresh();
    }

    private void Activate(int index)
    {
        if (index < 0 || index >= _entries.Count)
            return;
        var e = _entries[index];
        if (e.IsPlaceholder)
            return; // the pending new-folder row names nothing on disk yet
        if (e.IsParent)
        {
            NavigateUp();
            return;
        }
        if (e.IsDir || e.IsDrive)
        {
            NavigateTo(e.FullPath);
            return;
        }
        if (_mode == FileBrowserMode.Open)
        {
            Result = e.FullPath;
            Confirmed?.Invoke(e.FullPath);
        }
        else if (_nameBox is not null)
        {
            _nameBox.Text = e.Name;
        }
    }

    private void OnSelect(int index)
    {
        FileEntry? entry = index >= 0 && index < _entries.Count && !_entries[index].IsPlaceholder ? _entries[index] : null;

        // The preview only switches to the multi state once the RESOLVED count exceeds one — raw
        // SelectedIndices can over-count (a placeholder or a directory riding along the selection),
        // and it is exactly that over-count the "2 files plus a placeholder" case guards against.
        List<FileEntry>? countable = _multiSelect ? SelectedEntriesForResolve().Where(IsCountableFile).ToList() : null;
        if (countable is { Count: > 1 })
            UpdatePreviewMulti(countable);
        else
            UpdatePreview(entry);

        if (_nameBox is null)
            return;

        // More than one row selected: echo every selected file's quoted name in the box, the same
        // shape the native Open dialog uses ("a.txt" "b.txt"), rather than only the last-clicked name.
        // Deliberately re-queries rather than reusing `countable` above — this filter's shape (and its
        // raw-count gate) predates the preview's placeholder-aware one and stays untouched so the name
        // box keeps its existing behaviour byte-for-byte.
        if (_multiSelect && _list.SelectedIndices.Count > 1)
        {
            var names = SelectedEntriesForResolve()
                .Where(e => !e.IsDir && !e.IsDrive && !e.IsParent)
                .Select(e => $"\"{e.Name}\"");
            _nameBox.Text = string.Join(' ', names);
            return;
        }

        if (entry is { } single && !single.IsDir && !single.IsDrive)
            _nameBox.Text = single.Name;
    }

    /// <summary>
    /// Every currently selected, non-placeholder-inclusive entry in row order (row order, not click
    /// order, so the name-box echo and the returned result list stay stable regardless of click
    /// sequence) — the multi-select counterpart of <see cref="SelectedEntry"/>. Placeholder exclusion
    /// itself happens inside <see cref="FileBrowserLogic.ResolveResults"/>, not here, so no caller of
    /// that method can forget the guard.
    /// </summary>
    private List<FileEntry> SelectedEntriesForResolve() =>
        _list.SelectedIndices.Where(i => i >= 0 && i < _entries.Count).OrderBy(i => i).Select(i => _entries[i]).ToList();

    /// <summary>
    /// True for a row that counts toward the multi-select preview's "N files selected" and its summed
    /// size — every plain-file row, with the placeholder, directories/drives, and the parent row
    /// excluded exactly as <see cref="FileBrowserLogic.ResolveResults"/> excludes them from a
    /// multi-select result (the T-6.19 placeholder rule: it is never counted as an item).
    /// </summary>
    private static bool IsCountableFile(FileEntry e) => !e.IsPlaceholder && !e.IsDir && !e.IsDrive && !e.IsParent;

    // Responsive: hide the preview pane when too narrow (the overlay) BEFORE the dock arranges, so
    // its space reflows to the list in the same pass. A bare Visible setter only repaints.
    public override void PerformLayout()
    {
        if (_previewPane is not null)
            _previewPane.Visible = Width >= 640;
        base.PerformLayout();
    }

    /// <summary>
    /// The selected listing entry, or null when nothing real is selected. The pending new-folder
    /// placeholder resolves to null: it names a directory that does not exist yet, so it must never
    /// reach <see cref="FileBrowserLogic.ResolveResult"/>.
    /// </summary>
    private FileEntry? SelectedEntry()
    {
        int i = _list.SelectedIndex;
        if (i < 0 || i >= _entries.Count)
            return null;
        var e = _entries[i];
        return e.IsPlaceholder ? null : e;
    }

    private void Confirm()
    {
        // An open inline editor owns the confirm gesture — the primary button commits the editor rather than the dialog.
        if (_editingPath)
        {
            CommitPathEdit();
            return;
        }
        if (IsCreatingFolder)
        {
            CommitNewFolder();
            return;
        }
        if (IsRenaming)
        {
            CommitRename();
            return;
        }

        int i = _list.SelectedIndex;
        FileEntry? selected = SelectedEntry();

        // In a multiSelect view, SelectFromClick moves SelectedIndex/the anchor onto the clicked row
        // even when a Ctrl-click just REMOVED it from SelectedIndices (toggle-off) — so once anything
        // is actually highlighted, the anchor only gets to drive the navigate check below if it is
        // itself part of that highlighted set. Without this, Ctrl-toggling a folder anchor off would
        // still navigate into it and silently discard the still-highlighted files. When nothing is
        // highlighted at all (arrow-key focus with no click yet), the anchor alone decides, same as a
        // single-select view.
        bool anchorIsHighlighted = !_multiSelect || _list.SelectedIndices.Count == 0 || _list.SelectedIndices.Contains(i);

        // A folder/drive/parent selection navigates into it — except Folder mode, where a selected
        // subfolder is the result.
        if (
            selected is { } sel
            && anchorIsHighlighted
            && (sel.IsDrive || sel.IsParent || (sel.IsDir && _mode != FileBrowserMode.Folder))
        )
        {
            Activate(i);
            return;
        }

        // Multi-select confirm: gated on the SAME anchor check above, so a selection whose HIGHLIGHTED
        // anchor is a directory still navigates (any other selected files are silently set aside,
        // exactly as a single-select directory pick would win over an unrelated typed name) — there is
        // no "which of several selected directories wins" case to resolve because only the anchor ever
        // decides navigate-vs-confirm. Any directory elsewhere in a file-anchored selection is excluded
        // from the result by ResolveResults, never blocks the confirm, and is never silently promoted.
        if (_multiSelect)
        {
            var paths = FileBrowserLogic.ResolveResults(_currentDir, SelectedEntriesForResolve(), _nameBox?.Text);
            if (paths.Count > 0)
            {
                Result = paths[0];
                ConfirmedMany?.Invoke(paths);
            }
            return;
        }

        var path = FileBrowserLogic.ResolveResult(_mode, _currentDir, selected, _nameBox?.Text);
        if (path is not null)
        {
            Result = path;
            Confirmed?.Invoke(path);
        }
    }

    // ── Test seams (HWND-free) ──
    internal void SeedForTest(string? currentDir, int selectedIndex, string typedName)
    {
        _currentDir = currentDir;
        Refresh();
        if (selectedIndex >= 0 && selectedIndex < _entries.Count)
            _list.SelectedIndex = selectedIndex;
        if (_nameBox is not null)
            _nameBox.Text = typedName;
    }

    internal string? ResolveResultForTest() =>
        FileBrowserLogic.ResolveResult(_mode, _currentDir, SelectedEntry(), _nameBox?.Text);

    internal void SetSearchForTest(string query)
    {
        _search = query;
        Refresh();
    }

    internal int RefreshCountForTest => _refreshCount;

    internal string SearchQueryForTest => _search;

    /// <summary>Types into the search field without a live message loop — mirrors the TextChanged
    /// handler exactly, including its flush-on-empty branch.</summary>
    internal void TypeSearchForTest(string query)
    {
        _search = query;
        if (query.Length == 0)
            FlushSearch();
        else
            QueueSearch();
    }

    internal void FlushSearchForTest() => FlushSearch();

    /// <summary>The dispatcher instance backing search debounce, so a test can prove a flush swaps it
    /// out rather than reusing one whose in-flight delay may have just been cancelled.</summary>
    internal DebounceDispatcher SearchDebounceForTest => _searchDebounce;

    internal bool SearchCancellationRequestedForTest => _searchCts.IsCancellationRequested;

    /// <summary>The exact callback <see cref="QueueSearch"/> posts to <c>MessageLoop.BeginInvoke</c> —
    /// exercised directly so a test can land it after <c>Dispose</c> without depending on the
    /// real debounce timer or draining the static, process-wide MessageLoop invoke queue.</summary>
    internal void RunQueuedRefreshForTest() => RunQueuedRefresh();

    internal void SetPreviewImageForTest(byte[] bgraPremultiplied, int width, int height)
    {
        _previewImage.SetImage(bgraPremultiplied, width, height);
        _previewImage.Visible = true;
        _previewIcon.Visible = false;
    }

    /// <summary>Snapshot of the preview pane's observable state, beside the other *ForTest seams — one
    /// property rather than five, since the multi-select pins need all of it together.</summary>
    internal readonly record struct PreviewSnapshot(bool IsMulti, string Name, string Size, bool ImageVisible, bool IconVisible);

    internal PreviewSnapshot PreviewStateForTest =>
        new(_previewStack.Visible, _pvName.Text, _pvSize.Text, _previewImage.Visible, _previewIcon.Visible);

    internal IReadOnlyList<FileEntry> EntriesForTest => _entries;

    /// <summary>
    /// Replaces the listing with an arbitrary fixture, bypassing the real filesystem scan — needed to
    /// isolate the multi-select preview's placeholder exclusion from its directory exclusion (every
    /// placeholder the real UI ever creates is ALSO a directory, so a UI-driven selection cannot tell
    /// the two guards apart). <see cref="ListForTest"/>'s selection indices operate on row position
    /// only, so they stay valid against the replaced list without any further reconciliation.
    /// </summary>
    internal void SetEntriesForTest(IEnumerable<FileEntry> entries)
    {
        _entries.Clear();
        _entries.AddRange(entries);
    }

    internal Control? PreviewPaneForTest => _previewPane;

    internal Button NewFolderButtonForTest => _newFolderButton;

    internal IReadOnlyList<string> NavPathsForTest => _navPaths;

    internal IReadOnlyList<string> NavRowsForTest() => [.. _navItems.Select(item => item.Label)];

    internal static FileBrowserView CreateForTest(
        IDriveProbe driveProbe,
        Action<Action> postToUi,
        FileBrowserMode mode = FileBrowserMode.Open,
        IReadOnlyList<(string Label, string Path)>? quickAccess = null
    ) => new(mode, null, null, null, multiSelect: false, driveProbe, postToUi, quickAccess is null ? null : () => quickAccess);

    internal string? CurrentDirForTest => _currentDir;

    internal int SelectedNavIndexForTest()
    {
        for (int i = 0; i < _navItems.Count; i++)
            if (_navItems[i].IsSelected)
                return i;
        return -1;
    }

    internal ListBox ListForTest => _list;

    internal Panel EmptyOverlayForTest => _emptyOverlay;

    internal string StatusTextForTest => _statusBar.Message;

    internal void BeginNewFolderForTest() => BeginNewFolder();

    internal ContextMenu? BuildItemContextMenuForTest(int row) => BuildItemContextMenu(row);

    internal ContextMenu? BuildEmptyAreaContextMenuForTest() => BuildEmptyAreaContextMenu();

    internal bool PendingMoveForTest => _pendingMovePaths is not null;

    /// <summary>Test-only substitute for the blocking Yes/No <see cref="ThemedDialogs.Confirm(string, string?)"/>
    /// DeleteSelection would otherwise show, so its call/skip decision is verifiable without a real
    /// native dialog. Null (the default) leaves production behaviour unchanged.</summary>
    internal Func<string, string, bool>? ConfirmOverrideForTest { get; set; }

    /// <summary>Test-only substitute for the blocking <see cref="ThemedDialogs.Error"/> a failed
    /// Delete, Rename, or Paste would otherwise show. Null (the default) leaves production behaviour
    /// unchanged.</summary>
    internal Action<string, string>? ErrorOverrideForTest { get; set; }

    /// <summary>Test-only substitute for <see cref="FileBrowserCommands.CopyToClipboard"/>, so
    /// Cut/Copy's <c>_pendingMove</c> wiring is verifiable without touching the real system clipboard.
    /// Null (the default) leaves production behaviour unchanged.</summary>
    internal Func<IReadOnlyList<string>, bool>? CopyToClipboardOverrideForTest { get; set; }

    /// <summary>Test-only substitute for <see cref="FileBrowserCommands.PasteSources"/>, so Paste's
    /// enablement and dispatch are verifiable without touching the real, machine-global system
    /// clipboard (which another process, or a concurrently running test, can hold). Null (the default)
    /// leaves production behaviour unchanged.</summary>
    internal Func<string[]>? PasteSourcesOverrideForTest { get; set; }

    internal void BeginRenameForTest(int row) => BeginRename(row);

    internal TextBox? RenameEditorForTest => _renameBox;

    internal TextBox? NameBoxForTest => _nameBox;

    internal TextBox SearchBoxForTest => _searchBox;

    internal int RenameRowForTest => _renameRow;

    internal void ActivateForTest(int index) => Activate(index);

    internal TextBox? NewFolderEditorForTest => _newFolderBox;

    internal InlineEditorHost NewFolderHostForTest => _newFolderHost;

    internal int NewFolderRowForTest => _newFolderRow;

    internal BreadcrumbBar BreadcrumbForTest => _breadcrumb;

    internal TextBox? PathEditorForTest => _pathBox;

    internal bool IsEditingPathForTest => _editingPath;

    internal string NameBoxTextForTest => _nameBox?.Text ?? "";

    internal void PathEditBlurForTest() => OnPathEditBlur();

    /// <summary>
    /// The "several files selected" cue: two dimmed, offset silhouettes of the file glyph, painted
    /// behind the single full-opacity <see cref="_previewIcon"/> that sits on top of it in the hero
    /// panel's Z-order (<see cref="BuildPreviewPane"/> adds this control before that one). Its own
    /// paint never draws the front copy or a numeral — the count lives in <see cref="_pvName"/> — so
    /// this stays a small, private, no-new-public-API control rather than a general reusable one.
    /// </summary>
    private sealed class StackedFileGlyph : Control
    {
        private const float GlyphSize = 40f;

        private IPathBuilder? _cachedPath;

        public StackedFileGlyph() => UsesBoxModel = true;

        protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            var pathData = IconData.GetPathData(IconKind.File);
            if (pathData is null)
                return;

            if (_cachedPath is null)
            {
                _cachedPath = ctx.CreatePath();
                SvgPathParser.ParseToPath(_cachedPath, pathData, GlyphSize / 24f);
            }

            var dim = ResolveColor(ThemeColor.Muted).WithAlpha((byte)(255 * ThemeTokens.DisabledOpacity));
            float baseX = contentArea.X + (contentArea.Width - GlyphSize) / 2f;
            float baseY = contentArea.Y + (contentArea.Height - GlyphSize) / 2f;

            // Back-to-front: the farthest (most offset) layer paints first so nearer layers overlap
            // it. Both are dimmed the same amount — the front, full-opacity copy is the sibling
            // _previewIcon, painted after this control, not drawn here.
            for (int layer = 2; layer >= 1; layer--)
            {
                var state = ctx.SaveState();
                ctx.Translate(baseX + layer * Tokens.SpacingXs, baseY - layer * Tokens.SpacingXs);
                ctx.StrokePath(
                    _cachedPath,
                    dim,
                    IconPainter.DeviceStroke(IconPainter.DefaultStrokeWidth, GlyphSize / 24f),
                    NativeConstants.LineCapRound,
                    NativeConstants.LineJoinRound
                );
                ctx.RestoreState(state);
            }
        }

        protected override void OnDisposing()
        {
            _cachedPath?.Dispose();
            _cachedPath = null;
            base.OnDisposing();
        }
    }
}

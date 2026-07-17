namespace Darkraise.Win32UIShowcase.CodeEditor;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.CodeEditor.Model;
using Darkraise.Win32UIShowcase.CodeEditor.Providers;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// "Darkraise Studio" — the code-editor showcase shell (spec §2): menu title bar, icon
/// activity rail, explorer tree, document tabs hosting one <see cref="EditorCodeDisplay"/>
/// each, and a 24px status bar. View-first: this Window subclass builds and owns everything;
/// <see cref="EditorWorkspace"/> holds the non-visual state.
/// </summary>
internal sealed class CodeEditorWindow : Window
{
    private const int VkS = 0x53;
    private const int VkF = 0x46;
    private static readonly TimeSpan AnalysisDelay = TimeSpan.FromSeconds(4);

    private readonly EditorWorkspace _workspace = new();
    private readonly Dictionary<TabItem, EditorWorkspace.OpenDocument> _documents = [];
    private readonly Dictionary<TabItem, EditorCodeDisplay> _editors = [];
    private readonly Dictionary<TabItem, Control> _headers = [];

    private readonly TabControl _tabs;
    private readonly TreeView _tree;
    private readonly Label _titleLabel;
    private readonly Label _lineColCell;
    private readonly Button _problemsCell;
    private readonly Transition _analysisCell;
    private ContainerControl? _leadingCells;
    private bool _tornDown;
    private ThemeSettings? _themeSettings;
    private Popover? _themePopover;
    private ModalDialog? _aboutDialog;
    private Timer? _fadeReaper;
    private bool _findSeeded;

    private bool _minimapOn = true;
    private bool _whitespaceOn;
    private bool _wordWrapOn;
    private bool _indentGuidesOn;
    private MenuItem? _minimapItem;
    private MenuItem? _whitespaceItem;
    private MenuItem? _wordWrapItem;
    private MenuItem? _indentGuidesItem;

    public CodeEditorWindow()
    {
        Title = "Darkraise Studio";
        Width = 1200;
        Height = 760;
        MinWidth = 900;
        MinHeight = 600;

        _titleLabel = View.Label($"{SeedData.MainFile} · Darkraise.Win32UI")
            .FontSize(FontSize.Sm)
            .Color(ThemeColor.Subtle)
            .Build();
        _titleLabel.IsHitTestVisible = false;
        _lineColCell = StatusBarPanel.MonoCell("Ln 1, Col 1");
        _problemsCell = StatusBarPanel.InteractiveCell(ProblemsText(), () => { });
        _analysisCell = BuildAnalysisCell();
        _tabs = BuildTabs();
        _tree = BuildTree();

        TitleBar = BuildTitleBar();

        var root = View.DockPanel()
            .Dock(BuildStatusBar(), DockPosition.Bottom)
            .Dock(BuildRail(), DockPosition.Left)
            .Dock(BuildSidePanels(), DockPosition.Left)
            .Fill(_tabs)
            .Build();
        var teardown = new TeardownHook { OnTeardown = TearDown, Visible = false };
        root.Add(teardown);
        Add(root);

        foreach (var doc in _workspace.OpenDocuments)
            AddDocumentTab(doc);
        _tabs.ActiveTabIndex = 0;
        ActiveEditor()?.GoToLine(46);
        RefreshCaretCell();
        // Re-run after Show(): at construction time the editor has no viewport yet, so the
        // ctor call above places the caret but cannot center the line on screen.
        MessageLoop.BeginInvoke(() => ActiveEditor()?.GoToLine(46));

        _workspace.DirtyChanged += OnDirtyChanged;
        _workspace.AnalysisCompleted += OnAnalysisCompleted;
        _workspace.StartAnalysis(AnalysisDelay, MessageLoop.BeginInvoke);
        _tabs.ActiveTabChanged += _ => OnActiveTabChanged();
        _tabs.TabClosed += OnTabClosed;
        PreviewKeyDown += OnPreviewChord;
    }

    // ── Title bar (spec §2: menu left, centered muted title, caption buttons) ──

    private WindowTitleBar BuildTitleBar()
    {
        var menu = BuildMenu();
        // FW-3 (verified live): the standalone strip chrome reads as a foreign slab over the caption.
        menu.ShowChrome = false;
        // Menu fills whatever width it is offered; measure unbounded to get its intrinsic width
        // so the DockLayout's Left slot doesn't hand it the whole strip.
        menu.Width = menu.Measure(new Size(int.MaxValue, int.MaxValue)).Width;

        var centered = View.HStack(_titleLabel).Justify(StackJustify.Center).Align(StackAlign.Center).Build();
        var content = View.DockPanel().Dock(menu, DockPosition.Left).Fill(centered).Build();
        return new WindowTitleBar
        {
            Icon = new AppMark { Letter = "D", TileSize = 18 },
            TitleVisible = false,
            Content = content,
        };
    }

    private Menu BuildMenu()
    {
        _minimapItem = ToggleItem("Minimap", () => _minimapOn, v => ApplyToEditors(e => e.ShowMinimap = v));
        _wordWrapItem = ToggleItem("Word wrap", () => _wordWrapOn, v => ApplyToEditors(e => e.WordWrap = v));
        _whitespaceItem = ToggleItem("Whitespace", () => _whitespaceOn, v => ApplyToEditors(e => e.ShowWhitespace = v));
        _indentGuidesItem = ToggleItem("Indent guides", () => _indentGuidesOn, v => ApplyToEditors(e => e.ShowIndentGuides = v));

        var menu = new Menu();
        menu.Items.AddRange([
            new MenuItem
            {
                Text = "File",
                Children =
                {
                    Disabled("New File", "Ctrl+N"),
                    Disabled("Open File…", "Ctrl+O"),
                    MenuItem.Separator(),
                    Wired("Save", SaveActiveDocument, "Ctrl+S"),
                    Disabled("Save All"),
                    MenuItem.Separator(),
                    Wired("Exit", Close),
                },
            },
            new MenuItem
            {
                Text = "Edit",
                Children =
                {
                    Disabled("Undo", "Ctrl+Z"),
                    Disabled("Redo", "Ctrl+Y"),
                    MenuItem.Separator(),
                    Disabled("Cut", "Ctrl+X"),
                    Disabled("Copy", "Ctrl+C"),
                    Disabled("Paste", "Ctrl+V"),
                    MenuItem.Separator(),
                    Disabled("Find", "Ctrl+F"),
                    Disabled("Replace", "Ctrl+H"),
                },
            },
            new MenuItem
            {
                Text = "Selection",
                Children =
                {
                    Disabled("Select All", "Ctrl+A"),
                    Disabled("Expand Selection"),
                    MenuItem.Separator(),
                    Wired("Add Cursor Above", () => ActiveEditor()?.AddCaretAbove(), "Ctrl+Alt+Up"),
                    Wired("Add Cursor Below", () => ActiveEditor()?.AddCaretBelow(), "Ctrl+Alt+Down"),
                },
            },
            new MenuItem
            {
                Text = "View",
                Children =
                {
                    _minimapItem,
                    _wordWrapItem,
                    _whitespaceItem,
                    _indentGuidesItem,
                    MenuItem.Separator(),
                    Wired("Fold All", () => ActiveEditor()?.FoldAll()),
                    Wired("Unfold All", () => ActiveEditor()?.UnfoldAll()),
                    MenuItem.Separator(),
                    Wired("Toggle Theme", ToggleTheme),
                },
            },
            new MenuItem
            {
                Text = "Go",
                Children =
                {
                    Disabled("Go to File…", "Ctrl+P"),
                    Disabled("Go to Symbol…", "Ctrl+Shift+O"),
                    Disabled("Go to Line…", "Ctrl+G"),
                },
            },
            new MenuItem
            {
                Text = "Run",
                Children = { Disabled("Start Debugging", "F5"), Disabled("Run Without Debugging", "Ctrl+F5") },
            },
            new MenuItem
            {
                Text = "Help",
                Children = { Disabled("Documentation"), MenuItem.Separator(), Wired("About Darkraise Studio", ShowAbout) },
            },
        ]);
        return menu;
    }

    private static MenuItem Wired(string text, Action action, string? shortcut = null) =>
        new()
        {
            Text = text,
            ShortcutText = shortcut,
            Command = new RelayCommand(action),
        };

    private static MenuItem Disabled(string text, string? shortcut = null) =>
        new()
        {
            Text = text,
            ShortcutText = shortcut,
            IsEnabled = false,
        };

    private MenuItem ToggleItem(string text, Func<bool> get, Action<bool> apply)
    {
        MenuItem item = null!;
        item = new MenuItem
        {
            Text = text,
            Command = new RelayCommand(() =>
            {
                bool next = !get();
                SetToggleBacking(text, next);
                apply(next);
                item.Icon = next ? IconKind.Check : null;
            }),
        };
        item.Icon = get() ? IconKind.Check : null;
        return item;
    }

    private void SetToggleBacking(string text, bool value)
    {
        switch (text)
        {
            case "Minimap":
                _minimapOn = value;
                break;
            case "Word wrap":
                _wordWrapOn = value;
                break;
            case "Whitespace":
                _whitespaceOn = value;
                break;
            case "Indent guides":
                _indentGuidesOn = value;
                break;
        }
    }

    private void ApplyToEditors(Action<EditorCodeDisplay> apply)
    {
        foreach (var editor in _editors.Values)
        {
            apply(editor);
            editor.Invalidate();
        }
    }

    private static void ToggleTheme() =>
        ThemeManager.SetTheme(ThemeManager.Theme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);

    // ── Activity rail (spec §2/§3: collapsed Sidebar, 48px, overlay count badge) ──

    private readonly List<(SidebarItem Item, string Key)> _railItems = [];
    private readonly Dictionary<string, Control> _railPanels = [];

    private Sidebar BuildRail()
    {
        var sidebar = new Sidebar
        {
            IsCollapsed = true,
            CollapsedWidth = 48,
            ExpandedWidth = 48,
            ShowCollapseToggle = false,
        };
        var section = new SidebarSection();

        AddRailItem(section, new SidebarItem(IconKind.Files, "Explorer") { IsActive = true }, "explorer");
        AddRailItem(section, new SidebarItem(IconKind.Search, "Search"), "search");
        AddRailItem(
            section,
            new BadgedSidebarItem(IconKind.GitBranch, "Source control", SeedData.GitMarkedFileCount.ToString()),
            "scm"
        );
        AddRailItem(section, new SidebarItem(IconKind.Play, "Run and debug"), "run");
        AddRailItem(section, new SidebarItem(IconKind.Puzzle, "Extensions"), "extensions");
        sidebar.AddSection(section);

        var settings = new SidebarItem(IconKind.Settings, "Settings");
        sidebar.Footer = settings;
        _themeSettings = new ThemeSettings { Size = ThemeSettingsSize.Lg };
        _themePopover = new Popover
        {
            Target = settings,
            Content = _themeSettings,
            Placement = PopoverPlacement.RightEnd,
            ContentPadding = Popover.NoContentPadding,
            DismissOnTriggerClick = true,
            MaxWidth = 480,
            MaxHeight = 560,
        };
        return sidebar;
    }

    private void AddRailItem(SidebarSection section, SidebarItem item, string key)
    {
        section.AddItem(item);
        _railItems.Add((item, key));
        item.Click += () => ActivateRailPanel(key);
    }

    private void ActivateRailPanel(string key)
    {
        foreach (var (item, itemKey) in _railItems)
            item.IsActive = itemKey == key;
        foreach (var (panelKey, panel) in _railPanels)
            panel.Visible = panelKey == key;
    }

    /// <summary>
    /// The spec maps the rail count to a Badge overlay wrapping the SidebarItem, but
    /// SidebarSection only recognizes (and collapse-syncs) direct SidebarItem children —
    /// a Badge wrapper would fall out of both. Painting the count disc over the item
    /// keeps the stock rail behavior; colors are the Badge recipe's tokens.
    /// </summary>
    private sealed class BadgedSidebarItem(IconKind icon, string label, string count) : SidebarItem(icon, label)
    {
        protected override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
        {
            base.OnPaintForeground(ctx, contentArea);
            const float size = 14f;
            float x = Width - size - 4;
            float y = 3;
            ctx.FillEllipse(x, y, size, size, Tokens.Primary.Base);
            ctx.DrawText(count, Tokens.FontFamily, 9f, 0, Tokens.Primary.Foreground, x, y, size, size, hAlign: 1, vAlign: 1);
        }
    }

    // ── Explorer + rail panels (spec §2: 224px, SurfaceSidebar, swappable) ──

    private Panel BuildSidePanels()
    {
        var host = new SidePanelHost
        {
            Width = 224,
            Surface = SurfaceLevel.Sidebar,
            BorderThickness = new BorderThickness(0, 0, 1, 0),
        };

        var explorer = BuildExplorerPanel();
        host.Add(explorer);
        _railPanels["explorer"] = explorer;

        foreach (
            var (key, icon, line) in (ReadOnlySpan<(string, IconKind, string)>)
                [
                    ("search", IconKind.Search, "No search yet — this panel is dressing."),
                    ("scm", IconKind.GitBranch, "3 changed files, staged nowhere real."),
                    ("run", IconKind.Play, "Nothing to run in this showcase."),
                    ("extensions", IconKind.Puzzle, "No extensions installed."),
                ]
        )
        {
            var pane = View.Panel(PlaceholderPane.Build(icon, line)).Build();
            pane.Visible = false;
            host.Add(pane);
            _railPanels[key] = pane;
        }
        return host;
    }

    private Control BuildExplorerPanel()
    {
        var heading = View.Label("Explorer").FontSize(FontSize.Caption).Bold().Muted().Build();

        var collapseButton = ExplorerHeaderButton(IconKind.ChevronsDownUp, enabled: true);
        collapseButton.Click += CollapseAllFolders;
        var newFileButton = ExplorerHeaderButton(IconKind.FilePlus, enabled: false);
        var moreButton = ExplorerHeaderButton(IconKind.Ellipsis, enabled: false);

        var header = View.DockPanel()
            .Dock(
                View.HStack(newFileButton, collapseButton, moreButton).Gap(StackGap.Xs).Align(StackAlign.Center).Build(),
                DockPosition.Right
            )
            .Fill(View.HStack(heading).Align(StackAlign.Center).Build())
            .Build();
        header.Height = 34;
        header.Padding = new Padding(ThemeManager.Current.SpacingSm, 0);

        return View.DockPanel().Dock(header, DockPosition.Top).Fill(_tree).Build();
    }

    private static Button ExplorerHeaderButton(IconKind icon, bool enabled)
    {
        var button = View.Button("").Variant(ButtonVariant.Ghost).Width(24).Height(24).Build();
        button.Icon = icon;
        button.IconSize = 14f;
        button.Enabled = enabled;
        return button;
    }

    private void CollapseAllFolders()
    {
        void Collapse(TreeNode node)
        {
            node.IsExpanded = false;
            foreach (var child in node.Children)
                Collapse(child);
        }
        foreach (var node in _tree.Nodes)
            Collapse(node);
        _tree.RefreshNodes();
    }

    private TreeView BuildTree()
    {
        var tree = new TreeView { NodeHeight = 24, ShowBorder = false };
        var root = BuildTreeNode(SeedData.Workspace);
        tree.Nodes.Add(root);
        tree.RefreshNodes();

        if (FindNode(root, SeedData.MainFile) is { } main)
            tree.SelectedNode = main;

        tree.SelectionChanged += node =>
        {
            if (node?.Tag is string fileName)
                OpenFile(fileName);
        };
        return tree;
    }

    private static TreeNode BuildTreeNode(WorkspaceNode node)
    {
        var treeNode = new TreeNode
        {
            Text = node.Name,
            IsExpanded = node.IsFolder && !node.StartCollapsed,
            Icon = node.IsFolder ? IconKind.Folder : FileIcon(node.Name),
            Tag = node.IsFolder ? null : node.Name,
        };
        if (node.IsFolder)
            treeNode.ExpandedIcon = IconKind.FolderOpen;
        if (node.GitMark is { } mark)
            treeNode.TrailingDecorations.Add(TreeDecoration.Muted(mark));
        foreach (var child in node.Children)
            treeNode.Children.Add(BuildTreeNode(child));
        return treeNode;
    }

    private static IconKind FileIcon(string name) =>
        Path.GetExtension(name) switch
        {
            ".cs" => IconKind.FileCode,
            ".md" => IconKind.FileText,
            _ => IconKind.File,
        };

    private static TreeNode? FindNode(TreeNode node, string fileName)
    {
        if (node.Tag is string tag && tag == fileName)
            return node;
        foreach (var child in node.Children)
            if (FindNode(child, fileName) is { } found)
                return found;
        return null;
    }

    // ── Tabs + editors (spec §2/§5: Underline tabs, one CodeDisplay per document) ──

    private TabControl BuildTabs()
    {
        return new TabControl
        {
            Variant = TabVariant.Underline,
            Position = TabPosition.Top,
            CloseOnMiddleClick = true,
            CanReorderTabs = true,
            OverflowMode = TabOverflowMode.Menu,
        };
    }

    private void OpenFile(string fileName)
    {
        for (int i = 0; i < _tabs.Tabs.Count; i++)
        {
            if (_documents.TryGetValue(_tabs.Tabs[i], out var open) && open.FileName == fileName)
            {
                _tabs.ActiveTabIndex = i;
                return;
            }
        }
        if (_workspace.Open(fileName) is { } doc)
        {
            AddDocumentTab(doc);
            _tabs.ActiveTabIndex = _tabs.Tabs.Count - 1;
        }
    }

    private void AddDocumentTab(EditorWorkspace.OpenDocument doc)
    {
        var editor = CreateEditor(doc);
        var headerFactory = DirtyTabHeader.Create(
            IconKind.FileCode,
            t => _documents.TryGetValue(t, out var d) && d.IsDirty,
            CloseTab
        );
        var tab = new TabItem(doc.FileName)
        {
            Content = editor,
            IsClosable = true,
            HeaderTemplate = t =>
            {
                var header = headerFactory(t);
                _headers[t] = header;
                return header;
            },
        };
        _documents[tab] = doc;
        _editors[tab] = editor;
        _tabs.AddTab(tab);
    }

    private EditorCodeDisplay CreateEditor(EditorWorkspace.OpenDocument doc)
    {
        var editor = new EditorCodeDisplay
        {
            Code = _workspace.SeedCodeFor(doc),
            Language = doc.Language,
            ReadOnly = doc.IsPlaceholder,
            ShowLineNumbers = true,
            HighlightCurrentLine = true,
            ShowBorder = false,
            BracketColorization = true,
            ShowMinimap = _minimapOn,
            ShowBreadcrumbs = true,
            WordWrap = _wordWrapOn,
            ShowWhitespace = _whitespaceOn,
            ShowIndentGuides = _indentGuidesOn,
        };
        if (!doc.IsPlaceholder)
        {
            editor.SetBaseline(doc.Baseline);
            editor.ClearDocumentSymbolProviders();
            editor.AddDocumentSymbolProvider(new CSharpOutlineProvider());
            editor.ClearCompletionProviders();
            editor.AddCompletionProvider(new KeyEventArgsCompletionProvider());
            editor.AddCompletionProvider(new Darkraise.Win32UI.Controls.Completion.KeywordCompletionProvider());
            editor.AddCompletionProvider(new Darkraise.Win32UI.Controls.Completion.DocumentWordCompletionProvider());
            editor.AddSignatureHelpProvider(new CompleteSignatureHelpProvider());
            editor.AddInlayHintProvider(new ParameterInlayHintProvider());
            editor.AddCodeLensProvider(new ReferencesCodeLensProvider(ShowLensToast));
        }
        editor.StateChanged += () =>
        {
            _workspace.UpdateDirty(doc, editor.Code);
            if (ReferenceEquals(editor, ActiveEditor()))
                RefreshCaretCell();
        };
        return editor;
    }

    private void CloseTab(TabItem tab)
    {
        for (int i = 0; i < _tabs.Tabs.Count; i++)
        {
            if (ReferenceEquals(_tabs.Tabs[i], tab))
            {
                _tabs.RequestCloseTab(i);
                return;
            }
        }
    }

    private EditorCodeDisplay? ActiveEditor() =>
        _tabs.ActiveTab is { } tab && _editors.TryGetValue(tab, out var editor) ? editor : null;

    private void OnActiveTabChanged()
    {
        if (_tabs.ActiveTab is { } tab && _documents.TryGetValue(tab, out var doc))
            _titleLabel.Text = $"{doc.FileName} · Darkraise.Win32UI";
        RefreshCaretCell();
    }

    private void OnTabClosed(TabItem tab)
    {
        if (_documents.TryGetValue(tab, out var doc))
            _workspace.Close(doc);
        if (_editors.TryGetValue(tab, out var editor))
            editor.Dispose();
        _documents.Remove(tab);
        _editors.Remove(tab);
        _headers.Remove(tab);
    }

    private void OnDirtyChanged(EditorWorkspace.OpenDocument doc)
    {
        foreach (var (tab, tabDoc) in _documents)
        {
            if (!ReferenceEquals(tabDoc, doc))
                continue;
            if (_headers.TryGetValue(tab, out var header))
                DirtyTabHeader.Refresh(header);
        }
    }

    private void SaveActiveDocument()
    {
        if (_tabs.ActiveTab is not { } tab || !_documents.TryGetValue(tab, out var doc) || ActiveEditor() is not { } editor)
            return;
        if (doc.IsPlaceholder)
            return;
        _workspace.Save(doc, editor.Code);
        editor.SetBaseline(doc.Baseline);
    }

    private void ShowLensToast(string lens) =>
        Toast.Show(
            this,
            lens == "references" ? "References" : "Tests",
            "Symbol navigation is dressing in this showcase.",
            SemanticVariant.Info,
            position: NotificationPosition.BottomRight
        );

    private void ShowAbout()
    {
        if (_aboutDialog is null)
        {
            var body = View.VStack(
                    View.Label("Darkraise Studio").FontSize(FontSize.Emphasis).Bold().Build(),
                    View.Label("An IDE-style showcase for the Darkraise.Win32UI code editor:")
                        .FontSize(FontSize.Sm)
                        .Muted()
                        .Build(),
                    View.Label("highlighting, completion, diagnostics, find/replace, folding.")
                        .FontSize(FontSize.Sm)
                        .Muted()
                        .Build()
                )
                .Gap(StackGap.Sm)
                .Build();
            var ok = View.Button("OK").Variant(ButtonVariant.Primary).OnClick(() => _aboutDialog!.IsOpen = false).Build();
            _aboutDialog = View.ModalDialog("About Darkraise Studio", body, ok);
            Add(_aboutDialog);
        }
        _aboutDialog.IsOpen = true;
    }

    // ── Status bar (spec §3: 24px cells; Ln/Col mono, problems live, one-shot spinner) ──

    private Control BuildStatusBar()
    {
        var branch = StatusBarPanel.InteractiveCell(SeedData.BranchName, () => { });
        branch.Icon = IconKind.GitBranch;
        branch.IconSize = 12f;

        var leading = View.HStack(branch, _problemsCell, _analysisCell).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        _leadingCells = leading as ContainerControl;

        return StatusBarPanel.Build(
            leading,
            _lineColCell,
            StatusBarPanel.InteractiveCell("Spaces: 4", () => { }),
            StatusBarPanel.InteractiveCell("UTF-8", () => { }),
            StatusBarPanel.InteractiveCell("CRLF", () => { }),
            StatusBarPanel.InteractiveCell("C#", () => { }),
            new NotificationBell()
        );
    }

    private static Transition BuildAnalysisCell()
    {
        var cell = new Transition { Type = TransitionType.Fade, Show = true };
        var row = View.HStack(
                View.Spinner(Spinner.SpinnerSize.Sm, Spinner.SpinnerVariant.Muted),
                StatusBarPanel.TextCell("Running code analysis…")
            )
            .Gap(StackGap.Xs)
            .Align(StackAlign.Center)
            .Build();
        cell.Add(row);
        return cell;
    }

    private string ProblemsText() => $"⊗ {_workspace.ErrorCount}  ⚠ {_workspace.WarningCount}";

    private void RefreshCaretCell()
    {
        if (ActiveEditor() is { } editor)
            _lineColCell.Text = $"Ln {editor.CaretLine + 1}, Col {editor.CaretColumn + 1}";
    }

    private void OnAnalysisCompleted()
    {
        // A close can land in the narrow window after the analysis timer marshaled CompleteAnalysisNow
        // but before the loop drained it; TearDown unsubscribes this handler, but guard anyway so a
        // late publish never touches the disposed tree or arms an un-owned reaper Timer.
        if (_tornDown)
            return;
        _problemsCell.Text = ProblemsText();
        foreach (var (tab, doc) in _documents)
        {
            if (!_editors.TryGetValue(tab, out var editor))
                continue;
            if (doc.FileName == SeedData.MainFile)
                editor.SetDiagnostics(SeedData.CodeEditorDiagnostics);
            else if (doc.FileName == "CompletionSession.cs")
                editor.SetDiagnostics(SeedData.CompletionSessionDiagnostics);
        }
        _analysisCell.Show = false;
        // The faded-out cell still hosts a ticking Spinner (hidden IFrameTickables keep
        // ticking — only disposal unregisters them); reap the whole cell after the fade.
        _fadeReaper?.Dispose();
        _fadeReaper = new Timer(
            _ =>
            {
                _fadeReaper?.Dispose();
                _fadeReaper = null;
                MessageLoop.BeginInvoke(() =>
                {
                    if (!_tornDown)
                        _leadingCells?.Remove(_analysisCell);
                });
            },
            null,
            TimeSpan.FromMilliseconds(600),
            Timeout.InfiniteTimeSpan
        );
    }

    // ── Hotkeys (Ctrl+S save; Ctrl+F seeds the mockup query on first open) ──

    private bool OnPreviewChord(KeyChord chord)
    {
        if (chord == new KeyChord(VkS, Ctrl: true, Shift: false, Alt: false))
        {
            SaveActiveDocument();
            return true;
        }
        if (chord == new KeyChord(VkF, Ctrl: true, Shift: false, Alt: false) && !_findSeeded && ActiveEditor() is { } editor)
        {
            if (_tabs.ActiveTab is { } tab && _documents.TryGetValue(tab, out var doc) && doc.FileName == SeedData.MainFile)
            {
                editor.ShowFindBar(SeedData.FindSeedQuery);
                // The mockup opens on "1 of 2", but Find selects the match at-or-after the
                // caret — which boots at line 46, past the first occurrence. Wrap to match 1.
                for (int i = 0; editor.MatchCount > 0 && editor.CurrentMatchIndex != 0 && i < editor.MatchCount; i++)
                    editor.FindNext();
                _findSeeded = true;
                return true;
            }
        }
        return false;
    }

    private void TearDown()
    {
        _tornDown = true;
        _workspace.AnalysisCompleted -= OnAnalysisCompleted; // a late marshaled CompleteAnalysisNow is now inert
        _workspace.Dispose();
        _fadeReaper?.Dispose();
        _fadeReaper = null;
        _themePopover?.Dispose();
        _themePopover = null;
        _themeSettings?.Dispose();
        _themeSettings = null;
    }

    // Re-resolve the right-edge separator on a live theme flip: a baked BorderColor property would not
    // (Control stores the concrete value); the View menu switches theme live.
    private sealed class SidePanelHost : Panel
    {
        protected override BoxStyle ComputeBoxStyle() =>
            base.ComputeBoxStyle() with
            {
                BorderColor = ThemeManager.Current.BorderSubtle,
            };
    }

    private sealed class TeardownHook : Panel
    {
        public Action? OnTeardown { get; init; }

        protected override void OnDisposing()
        {
            OnTeardown?.Invoke();
            base.OnDisposing();
        }
    }

    // ── Test seams (HWND-free; see CodeEditorWindowTests) ──

    internal TabControl TabsForTest => _tabs;
    internal TreeView TreeForTest => _tree;
    internal EditorWorkspace WorkspaceForTest => _workspace;
    internal Label LineColCellForTest => _lineColCell;
    internal Button ProblemsCellForTest => _problemsCell;
    internal Label TitleLabelForTest => _titleLabel;
    internal EditorCodeDisplay? ActiveEditorForTest => ActiveEditor();

    internal void OpenFileForTest(string fileName) => OpenFile(fileName);

    internal void SaveActiveForTest() => SaveActiveDocument();
}

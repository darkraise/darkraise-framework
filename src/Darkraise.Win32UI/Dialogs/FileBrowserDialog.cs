namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

internal enum FileBrowserMode
{
    Open,
    Save,
    Folder,
}

/// <summary>
/// Themed file/folder browser built with Win32UI controls — a navigable directory listing
/// (drives, folders, filtered files) with double-click navigation, a filename box (Open/Save),
/// and a filter selector. Returns the chosen path, or null on cancel.
/// </summary>
internal sealed class FileBrowserDialog
{
    private readonly record struct Entry(string Name, string FullPath, bool IsDir, bool IsDrive, bool IsParent);

    private FileBrowserMode _mode;
    private ModalHostWindow _dialog = null!;
    private ListBox _list = null!;
    private Label _pathLabel = null!;
    private TextBox? _nameBox;
    private string? _currentDir; // null = the drives ("This PC") view
    private (string Label, string[] Patterns)[] _filters = [];
    private int _filterIndex;
    private readonly List<Entry> _entries = [];

    public string? Result { get; private set; }

    public string? Show(IntPtr owner, FileBrowserMode mode, string title, string? filter, string? initialDir, string? defaultName)
    {
        _mode = mode;
        _filters = ParseFilters(filter);
        _currentDir = initialDir is not null && Directory.Exists(initialDir) ? initialDir : Directory.GetCurrentDirectory();

        bool wide = mode != FileBrowserMode.Folder;
        _dialog = new ModalHostWindow
        {
            Title = title,
            Width = wide ? 680 : 520,
            Height = wide ? 540 : 460,
        };

        // ── Top bar: Up + current path ──
        var upBtn = new Button
        {
            Icon = IconKind.ArrowUp,
            Variant = ButtonVariant.Ghost,
            IconSize = 16f,
            Width = 34,
            Height = 30,
        };
        upBtn.Click += NavigateUp;
        _pathLabel = new Label { Text = "", TextColor = ThemeColor.Muted };
        _pathLabel.Margin = new Margin(8, 6, 8, 0);

        var topBar = new Panel { Height = 46, Padding = new Padding(12, 8) };
        var topDock = new DockLayout();
        topDock.SetDockPosition(upBtn, DockPosition.Left);
        topDock.SetDockPosition(_pathLabel, DockPosition.Fill);
        topBar.Layout = topDock;
        topBar.Add(upBtn);
        topBar.Add(_pathLabel);

        // ── Listing ──
        _list = new ListBox { ItemHeight = 26, ShowBorder = true };
        _list.Margin = new Margin(12, 4, 12, 4);
        _list.ItemTemplate = DrawEntry;
        _list.ItemActivated += Activate;
        _list.SelectionChanged += OnSelect;

        // ── Buttons ──
        string confirmText = mode switch
        {
            FileBrowserMode.Save => "Save",
            FileBrowserMode.Folder => "Select folder",
            _ => "Open",
        };
        var confirm = new Button
        {
            Text = confirmText,
            Variant = ButtonVariant.Primary,
            Width = mode == FileBrowserMode.Folder ? 130 : 90,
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
        cancel.Click += () =>
        {
            Result = null;
            _dialog.Close();
        };

        var buttonRow = new Panel
        {
            Height = 56,
            Padding = new Padding(12, 10),
            Layout = new StackLayout(Orientation.Horizontal, 8),
        };
        buttonRow.Add(new SpacerControl());
        buttonRow.Add(cancel);
        buttonRow.Add(confirm);

        // A single root panel holds the whole layout: the dialog window fills its one child to the
        // client, and this panel's DockLayout arranges the bars (top/bottom) around the list (fill).
        var dock = new DockLayout();
        var root = new Panel { Layout = dock };

        dock.SetDockPosition(topBar, DockPosition.Top);
        root.Add(topBar);
        dock.SetDockPosition(buttonRow, DockPosition.Bottom); // bottommost
        root.Add(buttonRow);

        // ── Filename + filter row (Open/Save only) — sits above the button row ──
        if (mode != FileBrowserMode.Folder)
        {
            _nameBox = new TextBox { Placeholder = "File name", Text = defaultName ?? "" };
            _nameBox.Margin = new Margin(0, 0, 8, 0);

            var filterCombo = new ComboBox { Width = 200 };
            foreach (var f in _filters)
                filterCombo.Items.Add(f.Label);
            filterCombo.SelectedIndex = 0;
            filterCombo.SelectionChanged += i =>
            {
                _filterIndex = i;
                Refresh();
            };

            var nameRow = new Panel { Height = 40, Padding = new Padding(12, 4) };
            var nameDock = new DockLayout();
            nameDock.SetDockPosition(filterCombo, DockPosition.Right);
            nameDock.SetDockPosition(_nameBox, DockPosition.Fill);
            nameRow.Layout = nameDock;
            nameRow.Add(filterCombo);
            nameRow.Add(_nameBox);

            dock.SetDockPosition(nameRow, DockPosition.Bottom);
            root.Add(nameRow);
        }

        dock.SetDockPosition(_list, DockPosition.Fill);
        root.Add(_list);

        _dialog.Add(root);

        _dialog.DefaultAction = Confirm;
        _dialog.OnShown = () => _list.Focus();

        Refresh();
        DialogModalHost.Run(_dialog, owner);
        return Result;
    }

    private void DrawEntry(IDrawingContext ctx, ListBoxItemContext ictx)
    {
        if (ictx.Index < 0 || ictx.Index >= _entries.Count)
            return;
        var e = _entries[ictx.Index];
        var b = ictx.Bounds;
        const float iconSize = 16f;
        const float pad = 8f;
        float iconY = b.Y + (b.Height - iconSize) / 2f;
        var icon =
            e.IsParent ? IconKind.CornerLeftUp
            : e.IsDrive ? IconKind.HardDrive
            : e.IsDir ? IconKind.Folder
            : IconKind.File;
        var iconColor =
            ictx.IsSelected ? ictx.Tokens.Primary.Foreground
            : e.IsDir || e.IsDrive ? ictx.Tokens.Primary.Base
            : ictx.Tokens.ForegroundMuted;
        ictx.DrawIcon(ctx, icon, b.X + pad, iconY, iconSize, iconColor, 1.8f);

        var textColor = ictx.IsSelected ? ictx.Tokens.Primary.Foreground : ictx.Tokens.Foreground;
        float textX = b.X + pad + iconSize + 8;
        ctx.DrawText(
            e.Name,
            ictx.Tokens.FontFamily,
            ictx.Tokens.FontSizeMd,
            0,
            textColor,
            textX,
            b.Y,
            b.Width - (textX - b.X) - pad,
            b.Height,
            0,
            1
        );
    }

    private void Refresh()
    {
        _entries.Clear();

        if (_currentDir is null)
        {
            _pathLabel.Text = "This PC";
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady)
                    continue;
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name : $"{d.Name}  ({d.VolumeLabel})";
                _entries.Add(new Entry(label, d.Name, IsDir: true, IsDrive: true, IsParent: false));
            }
        }
        else
        {
            _pathLabel.Text = _currentDir;
            _entries.Add(new Entry("..", _currentDir, IsDir: true, IsDrive: false, IsParent: true));
            try
            {
                foreach (
                    var dir in Directory
                        .EnumerateDirectories(_currentDir)
                        .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                )
                    _entries.Add(new Entry(Path.GetFileName(dir), dir, IsDir: true, IsDrive: false, IsParent: false));

                if (_mode != FileBrowserMode.Folder)
                    foreach (
                        var file in Directory
                            .EnumerateFiles(_currentDir)
                            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    )
                        if (MatchesFilter(Path.GetFileName(file)))
                            _entries.Add(new Entry(Path.GetFileName(file), file, IsDir: false, IsDrive: false, IsParent: false));
            }
            catch
            {
                // Inaccessible directory (permissions / removed media): show just the ".." entry.
            }
        }

        _list.Items.Clear();
        foreach (var e in _entries)
            _list.Items.Add(e.Name);
        _list.SelectedIndex = -1;
        _list.ScrollToTop();
        _list.Invalidate();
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

        if (e.IsParent)
        {
            NavigateUp();
            return;
        }
        if (e.IsDir || e.IsDrive)
        {
            _currentDir = e.FullPath;
            Refresh();
            return;
        }
        // A file: Open chooses it immediately; Save fills the name box.
        if (_mode == FileBrowserMode.Open)
        {
            Result = e.FullPath;
            _dialog.Close();
        }
        else if (_nameBox is not null)
        {
            _nameBox.Text = e.Name;
        }
    }

    private void OnSelect(int index)
    {
        if (index < 0 || index >= _entries.Count || _nameBox is null)
            return;
        var e = _entries[index];
        if (!e.IsDir && !e.IsDrive)
            _nameBox.Text = e.Name;
    }

    private void Confirm()
    {
        int i = _list.SelectedIndex;
        Entry? selected = i >= 0 && i < _entries.Count ? _entries[i] : null;

        if (_mode == FileBrowserMode.Folder)
        {
            // The parent (".." ) and drive entries navigate rather than select.
            if (selected is { IsParent: true } or { IsDrive: true })
            {
                Activate(i);
                return;
            }
            // A selected subfolder wins; otherwise the directory currently shown.
            if (selected is { IsDir: true, IsDrive: false, IsParent: false } s)
                Result = s.FullPath;
            else if (_currentDir is not null)
                Result = _currentDir;
            if (Result is not null)
                _dialog.Close();
            return;
        }

        // A folder/drive/parent selection with Enter or the button navigates into it.
        if (selected is { } sel && (sel.IsDir || sel.IsDrive || sel.IsParent))
        {
            Activate(i);
            return;
        }

        if (_mode == FileBrowserMode.Open)
        {
            if (selected is { IsDir: false } file)
            {
                Result = file.FullPath;
                _dialog.Close();
                return;
            }
            // A typed name: accept a rooted path directly (valid even in the drives view), else
            // resolve it against the current directory. Open requires the file to exist.
            var typed = _nameBox?.Text.Trim() ?? "";
            if (typed.Length == 0)
                return;
            var path =
                Path.IsPathRooted(typed) ? typed
                : _currentDir is not null ? Path.Combine(_currentDir, typed)
                : null;
            if (path is not null && File.Exists(path))
            {
                Result = path;
                _dialog.Close();
            }
        }
        else // Save
        {
            var typed = _nameBox?.Text.Trim() ?? "";
            if (typed.Length == 0)
                return;
            if (Path.IsPathRooted(typed))
                Result = typed;
            else if (_currentDir is not null)
                Result = Path.Combine(_currentDir, typed);
            if (Result is not null)
                _dialog.Close();
        }
    }

    // ── Filter parsing/matching ──

    private bool MatchesFilter(string fileName)
    {
        if (_filters.Length == 0)
            return true;
        var patterns = _filters[Math.Clamp(_filterIndex, 0, _filters.Length - 1)].Patterns;
        foreach (var raw in patterns)
        {
            var p = raw.Trim();
            if (p is "*.*" or "*" or "")
                return true;
            if (p.StartsWith("*.", StringComparison.Ordinal))
            {
                if (fileName.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            else if (string.Equals(p, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    // "Desc (*.png)|*.png|All files|*.*" → [(Desc, [*.png]), (All files, [*.*])]. Patterns may be ';'-separated.
    private static (string Label, string[] Patterns)[] ParseFilters(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return [("All files (*.*)", ["*.*"])];

        var parts = filter.Split('|');
        var result = new List<(string, string[])>();
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var label = parts[i];
            var patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            result.Add((label, patterns.Length > 0 ? patterns : ["*.*"]));
        }
        return result.Count > 0 ? result.ToArray() : [("All files (*.*)", ["*.*"])];
    }
}

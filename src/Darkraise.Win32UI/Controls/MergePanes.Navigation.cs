using Darkraise.Git.Conflicts;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

public sealed partial class MergePanes
{
    private const int VkControl = 0x11,
        VkShift = 0x10,
        VkF6 = 0x75,
        VkN = 0x4E,
        VkP = 0x50,
        VkY = 0x59,
        VkZ = 0x5A;

    private readonly Label _counter = new() { Wrap = false };
    private readonly Button _previous = new()
    {
        Icon = IconKind.ChevronUp,
        Variant = ButtonVariant.Ghost,
        Enabled = false,
    };
    private readonly Button _next = new()
    {
        Icon = IconKind.ChevronDown,
        Variant = ButtonVariant.Ghost,
        Enabled = false,
    };
    private readonly List<Tooltip> _tips = [];
    private bool _syncingScroll;

    /// <summary>The icon of the button that goes to the previous conflict. Default <see cref="IconKind.ChevronUp"/>.</summary>
    public IconKind PreviousConflictIcon
    {
        get => _previous.Icon.GetValueOrDefault();
        set => _previous.Icon = value;
    }

    /// <summary>The icon of the button that goes to the next conflict. Default <see cref="IconKind.ChevronDown"/>.</summary>
    public IconKind NextConflictIcon
    {
        get => _next.Icon.GetValueOrDefault();
        set => _next.Icon = value;
    }

    internal Label CounterLabel => _counter;

    internal Button PreviousButton => _previous;

    internal Button NextButton => _next;

    private Panel BuildCounterRow()
    {
        var row = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, Tokens.SpacingXs)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        row.Add(_counter);
        row.Add(_previous);
        row.Add(_next);
        _previous.Click += () => CurrentConflict--;
        _next.Click += () => CurrentConflict++;
        _tips.Add(new Tooltip { Target = _previous, Text = "Previous conflict" });
        _tips.Add(new Tooltip { Target = _next, Text = "Next conflict" });
        return row;
    }

    protected override void OnDisposing()
    {
        foreach (var tip in _tips)
            tip.Dispose();
        _tips.Clear();
        base.OnDisposing();
    }

    private void UpdateCounter()
    {
        _counter.Text = $"{ConflictCount - UnresolvedCount}/{ConflictCount}";
        _counter.TextColor = UnresolvedCount == 0 ? ThemeColor.Success : ThemeColor.Destructive;
        _previous.Enabled = CurrentConflict > 0;
        _next.Enabled = CurrentConflict >= 0 && CurrentConflict < ConflictCount - 1;
    }

    /// <summary>Ctrl+Z undoes and Ctrl+Y or Ctrl+Shift+Z redoes in the result from any focus inside the panes; the focus
    /// stays where it is.</summary>
    protected internal override bool OnKeyDown(int keyCode)
    {
        // Only keys the focused control left unhandled arrive, so the result's own undo never runs twice. As in the
        // result, the key is claimed with nothing to undo, and passes on while the result is read-only.
        bool ctrl = InputState.IsKeyDown(VkControl);
        bool shift = InputState.IsKeyDown(VkShift);
        bool alt = InputState.IsKeyDown(VirtualKeys.Alt);
        CodeEditorCommand? command = (keyCode, ctrl, shift, alt) switch
        {
            (VkZ, true, false, false) => CodeEditorCommand.Undo,
            (VkZ, true, true, false) or (VkY, true, false, false) => CodeEditorCommand.Redo,
            _ => null,
        };
        return command is { } known && _result.ExecuteCommand(known) || base.OnKeyDown(keyCode);
    }

    // The keys the panes claim; every other key is the editor's own (preflight-121).
    private bool Claims(CodeDisplay pane, int keyCode, bool ctrl, bool shift, bool alt) =>
        alt && keyCode is VirtualKeys.Up or VirtualKeys.Down
        || keyCode == VkF6
        || keyCode == VirtualKeys.Apps
        || shift && keyCode == VirtualKeys.F10
        || !ctrl && !alt && !ReferenceEquals(pane, _result) && keyCode is VkN or VkP or VirtualKeys.Space;

    internal bool PaneKey(CodeDisplay pane, int keyCode, bool ctrl, bool shift, bool alt)
    {
        if (alt && keyCode is VirtualKeys.Up or VirtualKeys.Down)
        {
            CurrentConflict += keyCode == VirtualKeys.Down ? 1 : -1;
            return true;
        }
        if (keyCode == VkF6)
        {
            NextPane(pane, backwards: shift).Focus();
            return true;
        }
        if (keyCode == VirtualKeys.Apps || shift && keyCode == VirtualKeys.F10)
        {
            ShowConflictMenu(pane);
            return true;
        }
        bool side = !ReferenceEquals(pane, _result);
        if (side && !ctrl && !alt)
        {
            if (keyCode is VkN or VkP)
            {
                CurrentConflict += keyCode == VkN ? 1 : -1;
                return true;
            }
            if (keyCode == VirtualKeys.Space)
            {
                TickTask = ToggleTickAsync(CurrentConflict, theirs: ReferenceEquals(pane, _theirs));
                return true;
            }
        }
        return pane.HandleKey(keyCode, ctrl, shift, alt);
    }

    internal CodeDisplay NextPane(CodeDisplay from, bool backwards)
    {
        CodeDisplay[] order = [_theirs, _ours, _result];
        int index = Array.FindIndex(order, p => ReferenceEquals(p, from));
        return order[(index + (backwards ? order.Length - 1 : 1)) % order.Length];
    }

    internal IReadOnlyList<MenuItem> ConflictMenu(int conflict)
    {
        if (_document is null || _tracker is null || conflict < 0 || conflict >= ConflictCount)
            return [];
        var region = _document.Regions[new MergeResolution(_document).ConflictRegions[conflict]];
        var items = new List<MenuItem>();
        foreach (var choice in MergeLayout.ChoicesFor(region))
        {
            items.Add(
                new MenuItem
                {
                    Text = MergeLayout.ChoiceText(choice),
                    IsChecked = Choices[conflict] == choice,
                    Command = new RelayCommand(() => Choose(conflict, choice)),
                }
            );
        }
        items.Add(MenuItem.Separator());
        items.Add(
            new MenuItem
            {
                Text = "Clear",
                IsEnabled = Choices[conflict] is not null,
                Command = new RelayCommand(() => ClearChoice(conflict)),
            }
        );
        return items;
    }

    private void ShowConflictMenu(CodeDisplay pane)
    {
        if (CurrentConflict < 0)
            return;
        var menu = new ContextMenu();
        menu.Items.AddRange(ConflictMenu(CurrentConflict));
        menu.ShowAtControl(pane);
    }

    // The regions of the document as line ranges in one pane, common and conflict alike, in document order.
    private List<(int Start, int Count)> RegionLines(CodeDisplay pane)
    {
        var regions = new List<(int Start, int Count)>();
        if (_document is null || _tracker is null)
            return regions;
        IReadOnlyList<(int Start, int Count)> conflicts =
            ReferenceEquals(pane, _theirs) ? _theirsLines
            : ReferenceEquals(pane, _ours) ? _oursLines
            : _tracker.ConflictLines;
        int line = 0;
        int conflict = 0;
        foreach (var region in _document.Regions)
        {
            if (region.Kind == ConflictRegionKind.Common)
            {
                int next = conflict < conflicts.Count ? conflicts[conflict].Start : line + region.Ours.Count;
                regions.Add((line, Math.Max(0, next - line)));
                line = next;
                continue;
            }
            regions.Add(conflicts[conflict]);
            line = conflicts[conflict].Start + conflicts[conflict].Count;
            conflict++;
        }
        return regions;
    }

    private void ScrollToCurrentConflict()
    {
        if (CurrentConflict < 0 || _tracker is null)
            return;
        _syncingScroll = true;
        try
        {
            ScrollTo(_theirs, _theirsLines[CurrentConflict].Start - 1);
            ScrollTo(_ours, _oursLines[CurrentConflict].Start - 1);
            ScrollTo(_result, _tracker.ConflictLines[CurrentConflict].Start - 1);
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    private static void ScrollTo(CodeDisplay pane, int line, int within = 0) =>
        pane.VerticalScrollOffset = Math.Max(0, line) * Math.Max(1, pane.DebugRowHeight()) + within;

    // Keeps the other panes on the same region as the one that scrolled, at the same offset into it where it fits.
    private void SyncScroll(CodeDisplay source)
    {
        if (_syncingScroll || _tracker is null)
            return;
        int row = Math.Max(1, source.DebugRowHeight());
        int top = source.VerticalScrollOffset / row;
        // The part of a row the source is scrolled past its top line, carried over so every pane stays in step.
        int within = source.VerticalScrollOffset % row;
        var from = RegionLines(source);
        int index = from.FindLastIndex(r => r.Start <= top && (r.Count > 0 || r.Start < top));
        if (index < 0)
            return;
        int offset = top - from[index].Start;
        _syncingScroll = true;
        try
        {
            foreach (var pane in (CodeDisplay[])[_theirs, _ours, _result])
            {
                if (ReferenceEquals(pane, source))
                    continue;
                var target = RegionLines(pane)[index];
                ScrollTo(pane, target.Start + Math.Min(offset, Math.Max(0, target.Count - 1)), within);
            }
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    // The panes route their own keys and right-clicks through the owner.
    private sealed class MergePane(MergePanes owner) : CodeDisplay
    {
        protected internal override bool OnKeyDown(int keyCode)
        {
            bool ctrl = InputState.IsKeyDown(VkControl);
            bool shift = InputState.IsKeyDown(VkShift);
            bool alt = InputState.IsKeyDown(VirtualKeys.Alt);
            return owner.Claims(this, keyCode, ctrl, shift, alt)
                ? owner.PaneKey(this, keyCode, ctrl, shift, alt)
                : base.OnKeyDown(keyCode);
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            if (button == MouseButton.Right && owner.ConflictAtLine(this, LineAt(y)) is int conflict and >= 0)
            {
                owner.CurrentConflict = conflict;
                owner.ShowConflictMenu(this);
                return;
            }
            base.OnMouseDown(button, x, y);
        }

        private int LineAt(int y) => (y - TextAreaTopForTest() + VerticalScrollOffset) / Math.Max(1, DebugRowHeight());
    }

    private int ConflictAtLine(CodeDisplay pane, int line)
    {
        IReadOnlyList<(int Start, int Count)> conflicts =
            ReferenceEquals(pane, _theirs) ? _theirsLines
            : ReferenceEquals(pane, _ours) ? _oursLines
            : _tracker?.ConflictLines ?? [];
        for (var c = 0; c < conflicts.Count; c++)
        {
            var (start, count) = conflicts[c];
            if (line >= start && line < start + Math.Max(1, count))
                return c;
        }
        return -1;
    }
}

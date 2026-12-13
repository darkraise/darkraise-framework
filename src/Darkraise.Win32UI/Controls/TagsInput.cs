namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Multi-tag entry — mirrors the web template's <c>&lt;TagsInput&gt;</c>. Renders committed values as
/// removable <see cref="TagChip"/> pills wrapped in a <see cref="FlowLayout"/> well, followed by a Flat
/// ghost <see cref="TextBox"/>. Enter/comma/paste commit; Backspace/Left/Right/Delete navigate and
/// remove chips (text-input.md §TagsInput). Public surface kept source-compatible with the prior stub:
/// <see cref="Tags"/>, <see cref="TagsChanged"/>, <see cref="AddTag"/>, <c>View.TagsInput()</c>.
/// </summary>
public class TagsInput : Panel
{
    private readonly TextBox _ghost;
    private readonly List<string> _tags = []; // committed VALID values — the public Tags surface
    private readonly List<TagChip> _chips = []; // ALL chips (valid + invalid) in display order
    private int _selectedIndex = -1; // index into _chips; -1 = no chip selected (ghost owns the caret)
    private int _lastMeasuredHeight = -1; // decision 7 / Textarea.MaybeAutoGrow row-delta guard
    private FlowLayout _flow;

    public TagsInput()
    {
        UsesBoxModel = true;
        _flow = new FlowLayout(Tokens.SpacingXs, Tokens.SpacingXs);
        Layout = _flow;
        Padding = new Padding(Tokens.SpacingSm, Tokens.SpacingXs);

        _ghost = new TextBox
        {
            Flat = true, // kills the §M #11 double border — the well owns the only border
            Placeholder = "Add a tag",
            Height = Tokens.CellSm,
        };
        _ghost.Width = GhostMinWidth(); // reads _ghost.InnerTextPadding — must run after the field is set
        _ghost.TextChanged += OnGhostTextChanged;
        _ghost.Submitted += OnGhostSubmitted;
        _ghost.FocusGained += OnGhostFocusChanged;
        _ghost.FocusLost += OnGhostFocusChanged;
        _ghost.FocusVisibleChanged += OnGhostFocusChanged;
        _ghost.KeyInterceptor = HandleKeyIntercept;
        _ghost.PasteInterceptor = HandlePasteIntercept;
        Add(_ghost);
    }

    public IReadOnlyList<string> Tags => _tags;
    public event Action<IReadOnlyList<string>>? TagsChanged;

    /// <summary>Optional per-value gate. Null (default) accepts everything. A failing value is kept
    /// visible as an invalid chip (never dropped) and excluded from <see cref="Tags"/> — decision 5.</summary>
    public Func<string, bool>? TagValidator { get; set; }

    private bool _hasError;

    /// <summary>True while any invalid chip exists (recomputed on every chip add/remove); also
    /// externally settable for out-of-band validation, mirroring <see cref="NumberInput.HasError"/> — a
    /// later chip mutation still recomputes and can overwrite an external set.</summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    private bool _singleRow;

    /// <summary>decision 8: fixed <c>Cell</c> height, no wrap — chips lay out in one row and the well
    /// auto-scrolls so the ghost input stays visible as chips overflow-clip to the left. Interactive
    /// wheel/drag scrolling is deferred; this is the auto-scroll-to-editor slice only.</summary>
    public bool SingleRow
    {
        get => _singleRow;
        set
        {
            if (_singleRow == value)
                return;
            _singleRow = value;
            _lastMeasuredHeight = -1;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Add a committed tag — routes through the same commit pipeline as Enter/comma/paste
    /// (trim, duplicate-pulse, validate). Source-compatible with the prior stub's signature.</summary>
    public void AddTag(string tag) => CommitTag(tag);

    /// <summary>Remove a committed (valid) tag by value — the new decision-6-adjacent public API.</summary>
    public void RemoveTag(string tag)
    {
        var chip = _chips.FirstOrDefault(c => !c.IsInvalid && c.Label == tag);
        if (chip is not null)
            RemoveChip(chip);
    }

    // ── Test seams (headless — no live EDIT/message loop) ──

    internal TextBox GhostForTest => _ghost;
    internal IReadOnlyList<TagChip> ChipsForTest => _chips;
    internal int SelectedChipIndexForTest => _selectedIndex;

    internal bool SimulateKeyForTest(int vk) => HandleKeyIntercept(vk);

    internal bool SimulatePasteForTest(string clipboardText) => HandlePasteIntercept(clipboardText);

    // ── Commit pipeline (decision 4) ──

    private void CommitTag(string raw)
    {
        var trimmed = raw?.Trim() ?? "";
        if (trimmed.Length == 0)
            return;

        // Dedup by CHIP label, not the valid-only _tags set — re-entering a rejected value's text must
        // pulse the existing invalid chip, not stack a second identical one.
        if (_chips.Exists(c => c.Label == trimmed))
        {
            PulseExistingChip(trimmed);
            return;
        }

        bool valid = RunValidator(trimmed);
        InsertChip(trimmed, isInvalid: !valid);
        if (valid)
        {
            _tags.Add(trimmed);
            TagsChanged?.Invoke(_tags);
        }
        RefreshDerivedError();
        ClearChipSelection();
    }

    /// <summary>A throwing consumer validator is treated as INVALID (fail-closed, chip kept visible per
    /// the invalid recipe) — the typed-comma commit path runs inside the EDIT subclass proc frame, where
    /// an escaping exception crosses into native message-loop code and kills the process.</summary>
    private bool RunValidator(string trimmed)
    {
        try
        {
            return TagValidator?.Invoke(trimmed) ?? true;
        }
        catch
        {
            return false;
        }
    }

    private void PulseExistingChip(string trimmed) => _chips.FirstOrDefault(c => c.Label == trimmed)?.PulseDuplicate();

    private void InsertChip(string label, bool isInvalid)
    {
        var chip = new TagChip(label) { IsInvalid = isInvalid };
        chip.RemoveRequested += () => RemoveChip(chip);
        // The ghost stays the LAST child on every insertion (decision 2's Remove/Add reorder trick).
        Remove(_ghost);
        _chips.Add(chip);
        Add(chip);
        Add(_ghost);
        MaybeGrowHeight();
    }

    private void RemoveChip(TagChip chip)
    {
        int removedIndex = _chips.IndexOf(chip);
        if (removedIndex < 0)
            return;
        bool wasValid = !chip.IsInvalid;
        bool wasSelected = removedIndex == _selectedIndex;
        string label = chip.Label;

        chip.BeginExit(() =>
        {
            _chips.Remove(chip);
            Remove(chip); // ContainerControl.Remove — disposes + PerformLayout (instant reflow, decision 1)

            if (wasValid)
            {
                _tags.Remove(label);
                TagsChanged?.Invoke(_tags);
            }

            AdjustSelectionAfterRemoval(removedIndex, wasSelected);
            RefreshDerivedError();
            MaybeGrowHeight();
        });
    }

    private void AdjustSelectionAfterRemoval(int removedIndex, bool wasSelected)
    {
        if (wasSelected)
        {
            _selectedIndex = -1; // the chip is already gone — avoid SelectChip touching a stale index
            if (_chips.Count > 0)
                SelectChip(Math.Min(removedIndex, _chips.Count - 1)); // decision 6: nearest neighbor
            else
                InvalidateBoxStyle(animate: false); // focus-within may have changed (no chip, ghost only)
        }
        else if (_selectedIndex > removedIndex)
        {
            _selectedIndex--;
        }
    }

    private void RefreshDerivedError() => HasError = _chips.Exists(c => c.IsInvalid);

    // ── Ghost wiring ──

    private void OnGhostTextChanged(string text)
    {
        ClearChipSelection(); // decision 6: any typing clears chip selection back to the ghost
        if (!text.Contains(','))
            return;

        // decision 4: split on ALL commas — every completed segment commits; the remainder after the
        // last comma stays as ghost text (still being typed).
        var segments = text.Split(',');
        for (int i = 0; i < segments.Length - 1; i++)
            CommitTag(segments[i]);
        _ghost.Text = segments[^1];
    }

    private void OnGhostSubmitted()
    {
        CommitTag(_ghost.Text);
        _ghost.Text = "";
    }

    private void OnGhostFocusChanged()
    {
        if (!_ghost.IsFocused)
            ClearChipSelection(); // decision 3: selection clears on ghost blur
        InvalidateBoxStyle(animate: false);
    }

    /// <summary>decision 4 paste path: a comma-less paste returns false (native insertion); a
    /// comma-bearing paste commits EVERY segment including the last (unlike typed-comma, a paste is one
    /// atomic action with no "still typing" remainder) and swallows the paste.</summary>
    private bool HandlePasteIntercept(string clipboardText)
    {
        if (!clipboardText.Contains(','))
            return false;
        ClearChipSelection();
        foreach (var segment in clipboardText.Split(','))
            CommitTag(segment);
        _ghost.Text = "";
        return true;
    }

    // ── Keyboard (decision 6, via the 7.3 KeyInterceptor allowlist) ──

    private bool HandleKeyIntercept(int vk) =>
        vk switch
        {
            VirtualKeys.Back => HandleBackspace(),
            VirtualKeys.Left => HandleLeft(),
            VirtualKeys.Right => HandleRight(),
            VirtualKeys.Delete => HandleDeleteKey(),
            _ => false,
        };

    private bool HandleBackspace()
    {
        if (_ghost.Text.Length > 0 || _chips.Count == 0)
            return false; // native EDIT keeps deleting characters
        if (_selectedIndex < 0)
        {
            SelectChip(_chips.Count - 1); // first Backspace on an empty ghost selects the last chip
            return true;
        }
        DeleteSelectedChip(); // second Backspace deletes it
        return true;
    }

    private bool HandleDeleteKey()
    {
        if (_selectedIndex < 0)
            return false; // native forward-delete on the ghost
        DeleteSelectedChip();
        return true;
    }

    private void DeleteSelectedChip()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _chips.Count)
            return;
        RemoveChip(_chips[_selectedIndex]);
    }

    private bool HandleLeft()
    {
        if (_selectedIndex >= 0)
        {
            if (_selectedIndex > 0)
                SelectChip(_selectedIndex - 1);
            return true; // consumed — nothing further left of the first chip
        }
        if (_chips.Count == 0)
            return false;
        var (start, end) = _ghost.GetSelectionRange();
        if (start != 0 || end != 0)
            return false; // caret not at the very start — native caret move
        SelectChip(_chips.Count - 1);
        return true;
    }

    private bool HandleRight()
    {
        if (_selectedIndex < 0)
            return false; // the ghost owns Right natively
        if (_selectedIndex < _chips.Count - 1)
            SelectChip(_selectedIndex + 1);
        else
            ClearChipSelection(); // past the last chip returns to the ghost
        return true;
    }

    private void SelectChip(int index)
    {
        if (index == _selectedIndex)
            return;
        if (_selectedIndex >= 0 && _selectedIndex < _chips.Count)
            _chips[_selectedIndex].IsSelected = false;
        _selectedIndex = index;
        if (_selectedIndex >= 0 && _selectedIndex < _chips.Count)
            _chips[_selectedIndex].IsSelected = true;
        InvalidateBoxStyle(animate: false); // focus-within border also tracks chip selection
    }

    private void ClearChipSelection() => SelectChip(-1);

    // ── Box style (decision 2) ──

    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        bool focusWithin = _ghost.IsFocused || _selectedIndex >= 0;
        // BorderFocus, not Primary.Base: the two are numerically identical today, but the contract names
        // BorderFocus for the focus-within border — reading the semantic token keeps this well correct if
        // the tokens ever diverge.
        var borderColor =
            HasError ? Tokens.Destructive.Base
            : focusWithin ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        // §6/TI-6: the halo is keyboard-only. Chip selection is inherently keyboard navigation
        // (arrows from the ghost field), so a selected chip keeps the halo alongside the ghost's
        // own ring state; destructive-tinted while invalid.
        FocusRing? ring =
            _ghost.IsFocusVisible || _selectedIndex >= 0 ? FocusRing.Halo(Tokens, HasError ? Tokens.Destructive : null) : null;
        return new BoxStyle
        {
            Background = Tokens.SurfaceSunken,
            FieldEdge = WindowsAppearance.Edge(Enabled, focusWithin, HasError),
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = ring,
            ClipChildren = true,
        };
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        // Click on empty well space focuses the ghost (InputGroup's OnMouseDown shape) — skip when the
        // hit lands on a chip, which owns its own click (X removal).
        if (button == MouseButton.Left && !HitsAnyChip(x, y))
            _ghost.Focus();
    }

    private bool HitsAnyChip(int x, int y) => _chips.Any(c => x >= c.X && x < c.X + c.Width && y >= c.Y && y < c.Y + c.Height);

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    // ── Layout: wrap-and-grow (default) or SingleRow (decision 7/8) ──

    public override Size MeasureOverride(Size available) =>
        _singleRow ? MeasureSingleRow(available) : base.MeasureOverride(available);

    private Size MeasureSingleRow(Size available)
    {
        int w = HasExplicitWidth ? Width : Math.Min(320, available.Width);
        int h = HasExplicitHeight ? Height : Tokens.Cell;
        return new Size(w, h);
    }

    public override void PerformLayout()
    {
        if (_singleRow)
        {
            ArrangeSingleRow();
            return;
        }
        base.PerformLayout();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        _ghost.Enabled = Enabled;
        foreach (var chip in _chips)
            chip.Enabled = Enabled;
        base.ArrangeOverride(bounds);
    }

    /// <summary>decision 7: cache the FlowLayout-measured height and request a host re-layout only when
    /// it actually changed a whole row's worth — the Textarea.MaybeAutoGrow row-delta guard, applied via
    /// height (a reliable proxy: every row is a fixed CellSm increment, so height is unchanged iff row
    /// count is unchanged) instead of duplicating FlowLayout's own wrap algorithm.</summary>
    private void MaybeGrowHeight()
    {
        if (_singleRow || !HasExplicitWidth)
            return;
        int measured = _flow.Measure(Children, new Size(Width, int.MaxValue), Padding).Height;
        if (measured == _lastMeasuredHeight)
            return;
        _lastMeasuredHeight = measured;
        RequestHostLayout();
    }

    private void ArrangeSingleRow()
    {
        Rectangle? boundsOpt = IsVisualNode
            ? (Width > 0 && Height > 0 ? new Rectangle(0, 0, Width, Height) : null)
            : ResolveHwndBounds();
        if (boundsOpt is not { } bounds)
            return;

        var pad = Padding;
        int innerW = Math.Max(0, bounds.Width - pad.Horizontal);
        int innerH = Math.Max(0, bounds.Height - pad.Vertical);
        int gap = Tokens.SpacingXs;

        var items = new List<(Control Child, int Width)>(_chips.Count + 1);
        int totalW = 0;
        foreach (var chip in _chips)
        {
            int w = chip.Measure(new Size(int.MaxValue, innerH)).Width;
            items.Add((chip, w));
            totalW += w + gap;
        }
        int ghostW = _ghost.Measure(new Size(int.MaxValue, innerH)).Width;
        items.Add((_ghost, ghostW));
        totalW += ghostW;

        // Auto-scroll-to-editor: keep the rightmost content (the ghost) visible once the row overflows.
        int scrollX = Math.Max(0, totalW - innerW);
        int x = pad.Left - scrollX;
        foreach (var (child, w) in items)
        {
            child.ArrangeOverride(new Rectangle(x, pad.Top, w, innerH));
            x += w + gap;
        }
    }

    private Rectangle? ResolveHwndBounds()
    {
        if (Handle == IntPtr.Zero)
            return null;
        NativeMethods.GetClientRect(Handle, out var rect);
        return new Rectangle(0, 0, rect.Width, rect.Height);
    }

    // ── Theme ──

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        // The constructor snapshots SpacingXs into the FlowLayout at construction time, so a live
        // density switch must re-snapshot it too (Card/AdornedInput idiom).
        _flow = new FlowLayout(Tokens.SpacingXs, Tokens.SpacingXs);
        Layout = _flow;
        Padding = new Padding(Tokens.SpacingSm, Tokens.SpacingXs);
        _ghost.Height = Tokens.CellSm;
        _ghost.Width = GhostMinWidth();
        _lastMeasuredHeight = -1;
        InvalidateBoxStyle();
        RequestHostLayout();
    }

    private static int GhostMinWidth()
    {
        float chars = ThemeRenderer.MeasureText(new string('n', 8), Tokens.FontSizeMd).Width;
        return (int)MathF.Ceiling(chars) + TextBox.InnerTextPadding * 2;
    }
}

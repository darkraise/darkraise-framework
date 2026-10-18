namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A wrapping bar of <see cref="FilterChip"/>s. With <see cref="SingleSelection"/> it behaves like a
/// radio group: at most one chip is selected (Choice chips never deselect, so a group that starts with one selected keeps exactly one), the bar is one tab stop, and the arrow keys move
/// selection and focus together.
/// </summary>
public sealed class FilterChipGroup : Panel
{
    private readonly List<FilterChip> _chips = [];
    private readonly Dictionary<FilterChip, Action> _handlers = [];
    private bool _singleSelection;
    private bool _syncing;

    /// <summary>Creates an empty group that wraps its chips with the small spacing token between them.</summary>
    public FilterChipGroup() => Layout = new FlowLayout(Tokens.SpacingSm, Tokens.SpacingSm);

    /// <summary>
    /// Raised when the selection changes through a chip, after the other chips have been deselected
    /// (single selection) and the tab stop has moved. In single selection it also fires when the
    /// selected chip deselects itself.
    /// </summary>
    public event Action? SelectionChanged;

    /// <summary>
    /// Whether the group keeps at most one chip selected and acts as one tab stop. Setting it
    /// recomputes which chip is focusable; turning it on keeps the first selected chip and deselects
    /// the rest; it raises no <see cref="SelectionChanged"/>.
    /// </summary>
    public bool SingleSelection
    {
        get => _singleSelection;
        set
        {
            bool turningOn = value && !_singleSelection;
            _singleSelection = value;
            if (turningOn)
                KeepOnly(SelectedChip);
            UpdateTabStops();
        }
    }

    /// <summary>The chips in display order.</summary>
    public IReadOnlyList<FilterChip> Chips => _chips;

    /// <summary>The first selected chip, or null when none is selected.</summary>
    public FilterChip? SelectedChip => _chips.FirstOrDefault(chip => chip.IsSelected);

    /// <summary>Appends a chip to the bar and fades it in.</summary>
    /// <param name="chip">The chip to add. Ignored when the chip is already in the group.</param>
    public void AddChip(FilterChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (_chips.Contains(chip))
            return;
        _chips.Add(chip);
        Add(chip);
        Action handler = () => OnChipSelectedChanged(chip);
        _handlers[chip] = handler;
        chip.SelectedChanged += handler;
        chip.BeginEnter();
        if (_singleSelection && chip.IsSelected)
            KeepOnly(chip);
        UpdateTabStops();
    }

    /// <summary>Fades the chip out, removes it, and moves focus to a neighbour if it had focus.</summary>
    /// <param name="chip">The chip to remove; ignored when it is not in the group.</param>
    /// <param name="removed">Invoked after the chip has left <see cref="Chips"/> and focus has moved.</param>
    public void RemoveChip(FilterChip chip, Action? removed = null)
    {
        ArgumentNullException.ThrowIfNull(chip);
        int index = _chips.IndexOf(chip);
        if (index < 0)
            return;
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        bool hadFocus = router is not null && ReferenceEquals(router.FocusedControl, chip);
        chip.BeginExit(() =>
        {
            if (_handlers.Remove(chip, out var handler))
                chip.SelectedChanged -= handler;
            _chips.Remove(chip);
            Remove(chip);
            UpdateTabStops();
            if (hadFocus && _chips.Count > 0)
                router!.SetFocus(_chips[Math.Min(index, _chips.Count - 1)], focusVisible: true);
            removed?.Invoke();
        });
    }

    private void OnChipSelectedChanged(FilterChip chip)
    {
        if (_syncing)
            return;
        if (!_singleSelection)
        {
            SelectionChanged?.Invoke();
            return;
        }
        if (!chip.IsSelected)
        {
            UpdateTabStops();
            SelectionChanged?.Invoke();
            return;
        }
        KeepOnly(chip);
        UpdateTabStops();
        SelectionChanged?.Invoke();
    }

    private void KeepOnly(FilterChip? keep)
    {
        _syncing = true;
        try
        {
            foreach (var other in _chips)
            {
                if (!ReferenceEquals(other, keep))
                    other.IsSelected = false;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateTabStops()
    {
        if (!_singleSelection)
        {
            foreach (var chip in _chips)
                chip.Focusable = true;
            return;
        }
        var stop = SelectedChip ?? _chips.FirstOrDefault(chip => chip.Enabled);
        foreach (var chip in _chips)
            chip.Focusable = ReferenceEquals(chip, stop);
    }

    /// <inheritdoc />
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode is not (VirtualKeys.Left or VirtualKeys.Right))
            return base.OnKeyDown(keyCode);
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        int current = _chips.FindIndex(chip => ReferenceEquals(chip, router?.FocusedControl));
        if (current < 0)
            return base.OnKeyDown(keyCode);
        int step = keyCode == VirtualKeys.Left ? -1 : 1;
        int next = current + step;
        while (next >= 0 && next < _chips.Count && !_chips[next].Enabled)
            next += step;
        if (next < 0 || next >= _chips.Count)
            return true;
        var target = _chips[next];
        if (_singleSelection)
            target.IsSelected = true;
        router!.SetFocus(target, focusVisible: true);
        return true;
    }
}

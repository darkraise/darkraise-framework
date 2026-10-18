namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A wrapping bar of <see cref="FilterChip"/>s. With <see cref="SingleSelection"/> it behaves like a
/// radio group: exactly one chip is selected, the bar is one tab stop, and the arrow keys move
/// selection and focus together.
/// </summary>
public sealed class FilterChipGroup : Panel
{
    private readonly List<FilterChip> _chips = [];
    private bool _singleSelection;
    private bool _syncing;

    /// <summary>Creates an empty group that wraps its chips with the small spacing token between them.</summary>
    public FilterChipGroup() => Layout = new FlowLayout(Tokens.SpacingSm, Tokens.SpacingSm);

    /// <summary>
    /// Raised when the selection changes through a chip, after the other chips have been deselected
    /// (single selection) and the tab stop has moved.
    /// </summary>
    public event Action? SelectionChanged;

    /// <summary>
    /// Whether the group keeps exactly one chip selected and acts as one tab stop. Setting it
    /// recomputes which chip is focusable but does not change any selection.
    /// </summary>
    public bool SingleSelection
    {
        get => _singleSelection;
        set
        {
            _singleSelection = value;
            UpdateTabStops();
        }
    }

    /// <summary>The chips in display order.</summary>
    public IReadOnlyList<FilterChip> Chips => _chips;

    /// <summary>The first selected chip, or null when none is selected.</summary>
    public FilterChip? SelectedChip => _chips.FirstOrDefault(chip => chip.IsSelected);

    /// <summary>Appends a chip to the bar and fades it in.</summary>
    /// <param name="chip">The chip to add.</param>
    public void AddChip(FilterChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        _chips.Add(chip);
        Add(chip);
        chip.SelectedChanged += () => OnChipSelectedChanged(chip);
        chip.BeginEnter();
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
            return;
        _syncing = true;
        foreach (var other in _chips)
        {
            if (!ReferenceEquals(other, chip))
                other.IsSelected = false;
        }
        _syncing = false;
        UpdateTabStops();
        SelectionChanged?.Invoke();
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

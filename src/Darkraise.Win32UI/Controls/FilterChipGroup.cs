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
    private readonly Dictionary<FilterChip, Action?> _exiting = [];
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
        chip.EnabledChanged += UpdateTabStops;
        chip.BeginEnter();
        if (_singleSelection && chip.IsSelected)
            KeepOnly(chip);
        UpdateTabStops();
    }

    /// <summary>
    /// Takes the chip out of <see cref="Chips"/> and the tab order at once, moving focus on if it had it
    /// (to the tab stop in single selection, otherwise to a neighbour), then fades it out of the bar.
    /// </summary>
    /// <param name="chip">The chip to remove; ignored when it is not in the group.</param>
    /// <param name="removed">
    /// Invoked once the chip has faded out and left the bar. Removing a chip that is still fading adds this
    /// callback to the pending removal instead of starting another.
    /// </param>
    public void RemoveChip(FilterChip chip, Action? removed = null)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (_exiting.TryGetValue(chip, out var pending))
        {
            _exiting[chip] = pending + removed;
            return;
        }
        int index = _chips.IndexOf(chip);
        if (index < 0)
            return;
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        bool hadFocus = router is not null && ReferenceEquals(router.FocusedControl, chip);
        if (_handlers.Remove(chip, out var handler))
            chip.SelectedChanged -= handler;
        chip.EnabledChanged -= UpdateTabStops;
        _chips.RemoveAt(index);
        chip.Focusable = false;
        chip.IsHitTestVisible = false;
        UpdateTabStops();
        if (hadFocus && _chips.Count > 0)
        {
            var next = _singleSelection
                ? _chips.FirstOrDefault(other => other.Focusable) ?? _chips[Math.Min(index, _chips.Count - 1)]
                : _chips[Math.Min(index, _chips.Count - 1)];
            router!.SetFocus(next, focusVisible: true);
        }
        _exiting[chip] = removed;
        chip.BeginExit(() =>
        {
            _exiting.Remove(chip, out var callbacks);
            Remove(chip);
            callbacks?.Invoke();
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
        var stop = SelectedChip is { Enabled: true } selected ? selected : _chips.FirstOrDefault(chip => chip.Enabled);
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

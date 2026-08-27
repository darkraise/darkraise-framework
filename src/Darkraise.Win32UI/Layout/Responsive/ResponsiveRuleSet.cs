namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Per-control responsive state: the declared rules, the engine's own baseline store, the
/// last-applied effective values, and the memoised bucket.
/// </summary>
/// <remarks>
/// The baseline is stored here rather than read back from the control because the control's own
/// setters destroy it: <c>Control.Width</c> records its authored value unconditionally, above its
/// early return, so the engine writing Width would overwrite the very value it needs to restore.
/// </remarks>
public sealed class ResponsiveRuleSet
{
    private readonly List<ResponsiveRule> _rules = [];
    private readonly Dictionary<ResponsiveProperty, object?> _baseline = [];
    private readonly Dictionary<ResponsiveProperty, object?> _applied = [];

    public IReadOnlyList<ResponsiveRule> Rules => _rules;

    public bool IsEmpty => _rules.Count == 0;

    /// <summary>The bucket last resolved for this control; <see cref="int.MinValue"/> means "never resolved".</summary>
    public int LastBucket { get; set; } = int.MinValue;

    public void Add(ResponsiveProperty property, int minWidth, object? value) =>
        _rules.Add(new ResponsiveRule(property, minWidth, value));

    /// <summary>
    /// Records the authored value the cascade starts from. The first capture wins — a later rule on
    /// the same property must not re-baseline against a value the engine itself already wrote.
    /// </summary>
    public void CaptureBaseline(ResponsiveProperty property, object? current)
    {
        // ContainsKey, not a null check: null is a legitimate baseline (an unset layout manager).
        if (!_baseline.ContainsKey(property))
            _baseline[property] = current;
    }

    public bool TryGetBaseline(ResponsiveProperty property, out object? value) => _baseline.TryGetValue(property, out value);

    public bool TryGetApplied(ResponsiveProperty property, out object? value) => _applied.TryGetValue(property, out value);

    public void SetApplied(ResponsiveProperty property, object? value) => _applied[property] = value;
}

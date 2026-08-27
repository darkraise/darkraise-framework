namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;

public abstract partial class Control
{
    // Lazily allocated: Control is the base of ~90 types and most instances carry no rules.
    private ResponsiveRuleSet? _responsive;

    /// <summary>True when at least one responsive rule has been declared on this control.</summary>
    public bool HasResponsiveRules => _responsive is { IsEmpty: false };

    internal ResponsiveRuleSet? ResponsiveRulesOrNull => _responsive is { IsEmpty: false } set ? set : null;

    internal ResponsiveRuleSet EnsureResponsiveRules() => _responsive ??= new ResponsiveRuleSet();

    /// <summary>Whether a <c>.At</c> callback is declared at exactly <paramref name="minWidth"/>.</summary>
    internal bool HasResponsiveCallbackAt(int minWidth)
    {
        if (_responsive is null)
            return false;

        var rules = _responsive.Rules;
        for (int i = 0; i < rules.Count; i++)
            if (rules[i].Property == ResponsiveProperty.Callback && rules[i].MinWidth == minWidth)
                return true;

        return false;
    }

    /// <summary>
    /// Declares a rule and captures the property's current value as the cascade baseline.
    /// </summary>
    /// <remarks>
    /// The baseline is captured here, at declaration time, because the control's own setters destroy
    /// it once the engine starts writing: <c>Width</c> records its authored value unconditionally,
    /// above its early return, so reading the baseline back later would return whatever the engine
    /// last wrote rather than what the author set.
    /// </remarks>
    internal void AddResponsiveRule(ResponsiveProperty property, int minWidth, object? value)
    {
        var set = EnsureResponsiveRules();
        set.CaptureBaseline(property, ReadResponsiveValue(property));
        set.Add(property, minWidth, value);
    }

    /// <summary>
    /// Resolves every declared property against <paramref name="queryWidth"/> and assigns only the
    /// values that changed. A pass whose bucket is unchanged short-circuits without any write, which
    /// is what keeps a continuous resize drag from reassigning everything on every WM_SIZE tick.
    /// </summary>
    /// <returns>True when at least one property was actually written.</returns>
    internal bool ApplyResponsive(int queryWidth)
    {
        if (_responsive is not { IsEmpty: false } set)
            return false;

        int bucket = ResponsiveCascade.Bucket(set.Rules, queryWidth);
        if (bucket == set.LastBucket)
            return false;
        set.LastBucket = bucket;

        bool wrote = false;

        // Callbacks are replayed on bucket transitions only — never once per layout pass. Running
        // arbitrary user code on every WM_SIZE tick of a resize drag invites callbacks that rebuild
        // children mid-layout, mutating the child list while a layout manager iterates it. The bucket
        // check above already guarantees we are on a transition.
        if (ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.Callback, queryWidth, null) is Action<Control> callback)
        {
            callback(this);
            wrote = true;
        }

        for (int i = 0; i < set.Rules.Count; i++)
        {
            var property = set.Rules[i].Property;
            if (property == ResponsiveProperty.Callback || SeenEarlier(set.Rules, i, property))
                continue;

            set.TryGetBaseline(property, out var baseline);
            object? effective = ResponsiveCascade.Resolve(set.Rules, property, queryWidth, baseline);

            if (set.TryGetApplied(property, out var applied) && Equals(applied, effective))
                continue;

            set.SetApplied(property, effective);
            WriteResponsiveValue(property, effective);
            wrote = true;
        }

        return wrote;
    }

    /// <summary>Each property is resolved once per pass, at the index of its first declared rule.</summary>
    private static bool SeenEarlier(IReadOnlyList<ResponsiveRule> rules, int index, ResponsiveProperty property)
    {
        for (int i = 0; i < index; i++)
            if (rules[i].Property == property)
                return true;
        return false;
    }

    private object? ReadResponsiveValue(ResponsiveProperty property) =>
        property switch
        {
            ResponsiveProperty.Visible => Visible,
            // 0 is exactly how the Width setter clears its explicit flag, so it round-trips "auto".
            ResponsiveProperty.Width => HasExplicitWidth ? Width : 0,
            ResponsiveProperty.Height => HasExplicitHeight ? Height : 0,
            ResponsiveProperty.Margin => Margin,
            ResponsiveProperty.Padding => Padding,
            _ => ReadResponsiveValueCore(property),
        };

    private void WriteResponsiveValue(ResponsiveProperty property, object? value)
    {
        switch (property)
        {
            case ResponsiveProperty.Visible:
                Visible = (bool)value!;
                break;
            case ResponsiveProperty.Width:
                Width = (int)value!;
                break;
            case ResponsiveProperty.Height:
                Height = (int)value!;
                break;
            case ResponsiveProperty.Margin:
                Margin = (Margin)value!;
                break;
            case ResponsiveProperty.Padding:
                Padding = (Padding)value!;
                break;
            default:
                WriteResponsiveValueCore(property, value);
                break;
        }
    }

    /// <summary>Seam for control-specific responsive properties; see <c>LayoutPrimitives.Grid</c>.</summary>
    private protected virtual object? ReadResponsiveValueCore(ResponsiveProperty property) => null;

    /// <summary>Seam for control-specific responsive properties; see <c>LayoutPrimitives.Grid</c>.</summary>
    private protected virtual void WriteResponsiveValueCore(ResponsiveProperty property, object? value) { }
}

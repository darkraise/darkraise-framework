namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The shared Sm/Md/Lg size ramp for compact selection controls (CheckBox, RadioButton,
/// ToggleSwitch — design-system.md's size-ramp pattern). Deliberately distinct from
/// <see cref="ButtonSize"/> (actions.md-scoped, drives Button height/padding/label step) and
/// <see cref="Theming.FontSize"/> (a standalone type-ramp step with no indicator geometry): this
/// enum couples an indicator's footprint, its gap from the label, and the label's font size as
/// one resolved unit, read from a single per-control <c>SizeMetrics()</c> lookup by both measure
/// and paint.
/// </summary>
public enum ControlSize
{
    /// <summary>Compact — smaller indicator, gap, and label font than <see cref="Md"/>.</summary>
    Sm,

    /// <summary>Default — reproduces the framework's pre-ramp geometry exactly.</summary>
    Md,

    /// <summary>Comfortable — larger indicator, gap, and label font than <see cref="Md"/>.</summary>
    Lg,
}

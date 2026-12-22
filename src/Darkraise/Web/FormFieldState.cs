using System.Globalization;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>
/// A form field's state, which the page keeps apart from the markup once the user changes it: its value, selection,
/// checkedness, chosen option and focus. Read it anywhere on the owner thread; change it through
/// <see cref="WebPage.SetFieldValue"/>, <see cref="WebPage.SetFieldSelection"/> and <see cref="WebPage.SetSelectedIndex"/>,
/// or by input the page receives.
/// </summary>
public sealed class FormFieldState
{
    private FormFieldState(HtmlElement element, FormFieldKind kind)
    {
        Element = element;
        Kind = kind;
    }

    /// <summary>Gets the field's element.</summary>
    public HtmlElement Element { get; }

    /// <summary>Gets the kind of control.</summary>
    public FormFieldKind Kind { get; }

    /// <summary>
    /// Gets the value: a text field's or text area's text, a range's number, a select's chosen option's value; for a
    /// checkbox or radio button its <c>value</c> attribute, or <c>on</c>.
    /// </summary>
    public string Value { get; internal set; } = "";

    /// <summary>Gets where a text field's selection starts, in UTF-16 units; equal to the end for a caret.</summary>
    public int SelectionStart { get; internal set; }

    /// <summary>Gets where a text field's selection ends, in UTF-16 units.</summary>
    public int SelectionEnd { get; internal set; }

    /// <summary>Gets whether a checkbox or radio button is checked.</summary>
    public bool IsChecked { get; internal set; }

    /// <summary>Gets a select's chosen option's index among <see cref="Options"/>, or -1 for none.</summary>
    public int SelectedIndex { get; internal set; } = -1;

    /// <summary>Gets a select's options' labels, in order (those inside an <c>optgroup</c> included).</summary>
    public IReadOnlyList<string> Options { get; private set; } = [];

    /// <summary>Gets a text field's placeholder, or null.</summary>
    public string? Placeholder => Element.GetAttributeValue("placeholder");

    /// <summary>Gets whether the field is disabled, by its attribute or a disabled fieldset.</summary>
    public bool IsDisabled => FormStates.IsDisabled(Element);

    /// <summary>Gets whether the field has the page's focus.</summary>
    public bool IsFocused { get; internal set; }

    // A read-only field takes the focus, the caret and a selection, but no edit and no editor.
    internal bool IsReadOnly => IsText && Element.HasAttribute("readonly");

    internal bool IsText => Kind is FormFieldKind.TextField or FormFieldKind.TextArea;

    internal bool IsPassword => Element.GetAttributeValue("type")?.Equals("password", StringComparison.OrdinalIgnoreCase) == true;

    internal bool IsCheckable => Kind is FormFieldKind.CheckBox or FormFieldKind.Radio;

    // A select's option elements, in the order of Options.
    internal IReadOnlyList<HtmlElement> OptionElements { get; private set; } = [];

    // What a list box shows of its options; null for any other field.
    internal FieldOptions? List { get; private set; }

    // The value when the field took focus (or last fired change): change fires when it differs.
    internal string CommittedValue { get; set; } = "";

    internal double Minimum { get; private set; }

    internal double Maximum { get; private set; }

    // A range's step; 0 for any.
    internal double Step { get; private set; }

    // The field an element is, with its state from the markup; null for an element that is not a field (a button, a
    // hidden input, an image input).
    internal static FormFieldState? FromMarkup(HtmlElement element)
    {
        ReplacedKind replaced = ReplacedLayout.KindOf(element, scripting: false);
        FormFieldKind? kind = replaced switch
        {
            ReplacedKind.TextField when !IsHidden(element) => FormFieldKind.TextField,
            ReplacedKind.TextArea => FormFieldKind.TextArea,
            ReplacedKind.Select => FormFieldKind.Select,
            ReplacedKind.ListBox => FormFieldKind.ListBox,
            ReplacedKind.CheckBox => FormFieldKind.CheckBox,
            ReplacedKind.Radio => FormFieldKind.Radio,
            ReplacedKind.Range => FormFieldKind.Range,
            ReplacedKind.Color => FormFieldKind.Color,
            _ => null,
        };
        if (kind is not { } fieldKind)
            return null;
        var field = new FormFieldState(element, fieldKind);
        switch (fieldKind)
        {
            case FormFieldKind.TextArea:
                // The parser leaves a newline that starts the content; the standard drops it.
                string text = element.InnerText;
                field.Value = text.StartsWith('\n') ? text[1..] : text;
                break;
            case FormFieldKind.Select or FormFieldKind.ListBox:
                field.ReadOptions();
                break;
            case FormFieldKind.CheckBox or FormFieldKind.Radio:
                field.Value = element.GetAttributeValue("value") ?? "on";
                field.IsChecked = FormStates.IsChecked(element, SelectorContext.None);
                break;
            case FormFieldKind.Range:
                field.ReadRange();
                break;
            default:
                field.Value = StripNewlines(element.GetAttributeValue("value") ?? "");
                break;
        }
        field.SelectionStart = field.SelectionEnd = field.Value.Length;
        field.CommittedValue = field.Value;
        return field;
    }

    private static bool IsHidden(HtmlElement element) =>
        element.GetAttributeValue("type")?.Equals("hidden", StringComparison.OrdinalIgnoreCase) == true;

    // A text input's value holds no line breaks (HTML §4.10.5.1.2).
    internal static string StripNewlines(string value) =>
        value.Contains('\n') || value.Contains('\r') ? value.Replace("\r", "").Replace("\n", "") : value;

    private void ReadOptions()
    {
        var options = new List<HtmlElement>();
        foreach (HtmlElement child in Element.Children)
        {
            if (child.LocalName == "option")
                options.Add(child);
            else if (child.LocalName == "optgroup")
                options.AddRange(child.Children.Where(option => option.LocalName == "option"));
        }
        OptionElements = options;
        Options = [.. options.Select(Label)];
        SelectedIndex = options.FindIndex(option => FormStates.IsChecked(option, SelectorContext.None));
        Value = SelectedIndex >= 0 ? OptionValue(options[SelectedIndex]) : "";
        if (Kind == FormFieldKind.ListBox)
            List = new FieldOptions(Options, [.. options.Select(FormStates.IsDisabled)]);
    }

    private static string Label(HtmlElement option) =>
        option.GetAttributeValue("label") is { Length: > 0 } label ? label : Collapse(option.InnerText);

    internal static string OptionValue(HtmlElement option) => option.GetAttributeValue("value") ?? Collapse(option.InnerText);

    private static string Collapse(string text) =>
        string.Join(' ', text.Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries));

    // HTML §4.10.5.1.13: min 0, max 100 (or min when below it), step 1, the value clamped and snapped, by default the
    // middle.
    private void ReadRange()
    {
        Minimum = Number(Element.GetAttributeValue("min")) ?? 0;
        Maximum = Number(Element.GetAttributeValue("max")) ?? 100;
        if (Maximum < Minimum)
            Maximum = Minimum;
        string? step = Element.GetAttributeValue("step");
        Step =
            step?.Trim().Equals("any", StringComparison.OrdinalIgnoreCase) == true ? 0
            : Number(step) is > 0 and var s ? s
            : 1;
        double value = Number(Element.GetAttributeValue("value")) ?? Minimum + (Maximum - Minimum) / 2;
        Value = Format(Snap(value));
    }

    internal double RangeValue => double.Parse(Value, CultureInfo.InvariantCulture);

    // A range value clamped to [min, max] and to the nearest step from min; ties go up, as browsers round them.
    internal double Snap(double value)
    {
        value = Math.Clamp(value, Minimum, Maximum);
        if (Step <= 0)
            return value;
        double steps = Math.Floor((value - Minimum) / Step + 0.5);
        double snapped = Minimum + steps * Step;
        // A step that only rounding puts past the maximum is the maximum's.
        if (snapped > Maximum + Step * 1e-6)
            snapped -= Step;
        return Math.Clamp(snapped, Minimum, Maximum);
    }

    internal float Fraction => Maximum > Minimum ? (float)((RangeValue - Minimum) / (Maximum - Minimum)) : 0;

    internal static string Format(double value) => Math.Round(value, 10).ToString("R", CultureInfo.InvariantCulture);

    private static double? Number(string? text) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
        && double.IsFinite(value)
            ? value
            : null;
}

/// <summary>
/// How a host edits the focused text field (D14): the page asks it to lay an editor over the field's box when a text
/// input or text area takes focus, and to remove it when the field loses focus, moves or is covered. The editor reports
/// the user's edits through <see cref="WebPage.SetFieldValue"/> and <see cref="WebPage.SetFieldSelection"/>.
/// </summary>
public interface IFieldEditorHost
{
    /// <summary>Lays an editor over a field, showing its value with the caret or selection the field holds.</summary>
    /// <param name="field">The focused text field.</param>
    /// <param name="placement">Where the field's text goes and how it looks.</param>
    void OpenEditor(FormFieldState field, FieldEditorPlacement placement);

    /// <summary>Removes the editor opened for a field.</summary>
    /// <param name="field">The field.</param>
    void CloseEditor(FormFieldState field);
}

/// <summary>Where a field editor goes and how its text looks, in CSS pixels (the host multiplies by the zoom).</summary>
/// <param name="Bounds">The field's content box from the viewport's top left.</param>
/// <param name="Font">The field's font.</param>
/// <param name="Color">The text colour.</param>
/// <param name="Background">The field's background colour.</param>
/// <param name="IsMultiLine">Whether the field is a text area.</param>
/// <param name="IsPassword">Whether the field hides what is typed.</param>
public sealed record FieldEditorPlacement(
    DisplayRect Bounds,
    FontQuery Font,
    DisplayColor Color,
    DisplayColor Background,
    bool IsMultiLine,
    bool IsPassword = false
);

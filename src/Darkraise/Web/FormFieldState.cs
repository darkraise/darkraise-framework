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
    public string Value
    {
        get
        {
            ReadStale();
            return _value;
        }
        internal set
        {
            ReadStale();
            _value = value;
        }
    }

    /// <summary>Gets where a text field's selection starts, in UTF-16 units; equal to the end for a caret.</summary>
    public int SelectionStart { get; internal set; }

    /// <summary>Gets where a text field's selection ends, in UTF-16 units.</summary>
    public int SelectionEnd { get; internal set; }

    /// <summary>Gets whether a checkbox or radio button is checked.</summary>
    public bool IsChecked { get; internal set; }

    /// <summary>Gets a select's chosen option's index among <see cref="Options"/>, or -1 for none.</summary>
    public int SelectedIndex
    {
        get
        {
            ReadStale();
            return _selectedIndex;
        }
        internal set
        {
            ReadStale();
            _selectedIndex = value;
        }
    }

    /// <summary>Gets a select's options' labels, in order (those inside an <c>optgroup</c> included).</summary>
    public IReadOnlyList<string> Options
    {
        get
        {
            ReadStale();
            return _options;
        }
    }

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

    internal bool IsNumber =>
        Kind == FormFieldKind.TextField
        && Element.GetAttributeValue("type")?.Equals("number", StringComparison.OrdinalIgnoreCase) == true;

    internal bool IsCheckable => Kind is FormFieldKind.CheckBox or FormFieldKind.Radio;

    // A select's option elements, in the order of Options.
    internal IReadOnlyList<HtmlElement> OptionElements
    {
        get
        {
            ReadStale();
            return _optionElements;
        }
    }

    // What a list box shows of its options; null for any other field.
    internal FieldOptions? List
    {
        get
        {
            ReadStale();
            return _list;
        }
    }

    // The user or a script changed the value or the choice, or the checkedness: the markup's no longer shows (HTML's
    // dirty flags).
    internal bool IsDirty { get; set; }

    internal bool IsCheckedDirty { get; set; }

    // A select's options changed in the markup: they are read again when next asked for, however many changes came.
    internal bool IsStale { get; private set; }

    private string _value = "";
    private int _selectedIndex = -1;
    private IReadOnlyList<string> _options = [];
    private List<HtmlElement> _optionElements = [];
    private FieldOptions? _list;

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
                field.Value = AreaText(element);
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

    // The field's markup changed: an attribute of its own, or its content (null) or an option's.
    internal void MarkupChanged(string? attribute)
    {
        switch (Kind)
        {
            case FormFieldKind.Select or FormFieldKind.ListBox:
                IsStale = true;
                return;
            case FormFieldKind.CheckBox or FormFieldKind.Radio:
                if (attribute == "value")
                    Value = Element.GetAttributeValue("value") ?? "on";
                else if (attribute == "checked" && !IsCheckedDirty)
                    IsChecked = FormStates.IsChecked(Element, SelectorContext.None);
                return;
            case FormFieldKind.Range when attribute is "min" or "max" or "step" or "value":
                double value = RangeValue;
                ReadRange();
                if (IsDirty)
                    Value = Format(Snap(value));
                return;
            case FormFieldKind.TextArea when attribute is null && !IsDirty:
                SetText(AreaText(Element));
                return;
            case FormFieldKind.TextField or FormFieldKind.Color when attribute == "value" && !IsDirty:
                SetText(StripNewlines(Element.GetAttributeValue("value") ?? ""));
                return;
        }
    }

    // A value set by the markup or a script: the caret goes to its end, and it is what `change` compares with.
    internal void SetText(string value)
    {
        if (value != Value)
        {
            Value = value;
            SelectionStart = SelectionEnd = value.Length;
        }
        CommittedValue = value;
    }

    // The state the markup gives, as a form's reset does.
    internal void Reset()
    {
        IsDirty = IsCheckedDirty = false;
        switch (Kind)
        {
            case FormFieldKind.Select or FormFieldKind.ListBox:
                IsStale = true;
                break;
            case FormFieldKind.CheckBox or FormFieldKind.Radio:
                MarkupChanged("checked");
                break;
            case FormFieldKind.TextArea:
                MarkupChanged(null);
                break;
            default:
                MarkupChanged("value");
                break;
        }
    }

    private void ReadStale()
    {
        if (!IsStale)
            return;
        IsStale = false;
        HtmlElement? chosen = IsDirty && _selectedIndex >= 0 ? _optionElements[_selectedIndex] : null;
        bool none = IsDirty && chosen is null;
        ReadOptions();
        int at = chosen is null ? -1 : _optionElements.IndexOf(chosen);
        if (at < 0 && !none)
            return;
        _selectedIndex = at;
        _value = at >= 0 ? OptionValue(_optionElements[at]) : "";
    }

    // The parser leaves a newline that starts the content; the standard drops it.
    private static string AreaText(HtmlElement element)
    {
        string text = element.InnerText;
        return text.StartsWith('\n') ? text[1..] : text;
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
        _optionElements = options;
        _options = [.. options.Select(Label)];
        _selectedIndex = FormStates.SelectedByMarkup(Element, options);
        _value = _selectedIndex >= 0 ? OptionValue(options[_selectedIndex]) : "";
        if (Kind == FormFieldKind.ListBox)
            _list = new FieldOptions(_options, [.. options.Select(FormStates.IsDisabled)]);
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

    // What the field takes of a text the user enters over some of its value (HTML §4.10.18.3): a number field the characters
    // of numbers, another one what maxlength leaves room for.
    internal string Accept(string text, int replaced)
    {
        if (IsNumber)
            return string.Concat(text.Where(c => char.IsAsciiDigit(c) || c is '+' or '-' or '.' or 'e' or 'E'));
        if (MaxLength is not { } most || text.Length <= most - (Value.Length - replaced))
            return text;
        int room = Math.Max(0, most - (Value.Length - replaced));
        return text[..(room > 0 && char.IsSurrogatePair(text, room - 1) ? room - 1 : room)];
    }

    // The field's value after the user's edit made it another, with what the edit entered held to what the field takes; and
    // where the caret goes when some of it was left out.
    internal (string Value, int? Caret) AcceptEdit(string edited)
    {
        string value = Value;
        int before = value.AsSpan().CommonPrefixLength(edited);
        if (before > 0 && char.IsHighSurrogate(edited[before - 1]))
            before--;
        int after = 0;
        while (after < Math.Min(value.Length, edited.Length) - before && value[^(after + 1)] == edited[^(after + 1)])
            after++;
        if (after > 0 && char.IsLowSurrogate(edited[^after]))
            after--;
        string entered = edited[before..^after];
        string accepted = Accept(entered, value.Length - before - after);
        return accepted.Length == entered.Length
            ? (edited, null)
            : (string.Concat(edited.AsSpan(0, before), accepted, edited.AsSpan(edited.Length - after)), before + accepted.Length);
    }

    private int? MaxLength =>
        IsText
        && int.TryParse(Element.GetAttributeValue("maxlength"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int most)
        && most >= 0
            ? most
            : null;

    // A number field's value one step up or down (HTML §4.10.5.4): the next one that is a whole number of steps from min, or
    // else from the markup's value, and within min and max. Null when there is none.
    internal string? Stepped(bool up)
    {
        decimal? least = Exact(Element.GetAttributeValue("min"));
        decimal? most = Exact(Element.GetAttributeValue("max"));
        decimal step = Exact(Element.GetAttributeValue("step")) is > 0 and var given ? given : 1;
        decimal from = least ?? Exact(Element.GetAttributeValue("value")) ?? 0;
        decimal value = Exact(Value) ?? 0;
        if (least > most)
            return null;
        try
        {
            decimal steps = (value - from) / step;
            decimal next = from + (up ? Math.Floor(steps) + 1 : Math.Ceiling(steps) - 1) * step;
            if (next < least)
                next = least.Value;
            if (next > most)
                next = from + Math.Floor((most.Value - from) / step) * step;
            return Value.Length == 0 || (up ? next > value : next < value) ? Plain(next) : null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    // Decimal, so that three steps of 0.1 are 0.3.
    private static decimal? Exact(string? text) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value) ? value : null;

    private static string Plain(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private static double? Number(string? text) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
        && double.IsFinite(value)
            ? value
            : null;
}

/// <summary>
/// How a host edits the page's fields (D14). The page asks it to lay an editor over the field's box when a text input or
/// text area takes focus, and to remove it when the field loses focus, moves or is covered; the editor passes its keys to
/// <see cref="WebPage.DispatchKey"/> before it acts on them, and reports the user's edits through
/// <see cref="WebPage.SetFieldValue"/> and <see cref="WebPage.SetFieldSelection"/>. A select's options are the host's to
/// show too.
/// </summary>
public interface IFieldEditorHost
{
    /// <summary>
    /// Lays an editor over a field, showing its value with the caret or selection the field holds. The page asks again for
    /// the field whose editor is open when the field moved or looks different, or a script changed its value, selection or scroll offset:
    /// the editor takes them over and stays.
    /// </summary>
    /// <param name="field">The focused text field.</param>
    /// <param name="placement">Where the field's text goes and how it looks.</param>
    void OpenEditor(FormFieldState field, FieldEditorPlacement placement);

    /// <summary>Removes the editor opened for a field.</summary>
    /// <param name="field">The field.</param>
    void CloseEditor(FormFieldState field);

    /// <summary>
    /// Scrolls the text of the open editor, for the wheel over its field. The editor tells the page of every scroll of its own
    /// through <see cref="WebPage.SetFieldScroll"/>.
    /// </summary>
    /// <param name="field">The field.</param>
    /// <param name="deltaX">How far to the right, in CSS pixels.</param>
    /// <param name="deltaY">How far down.</param>
    /// <returns>Whether the text moved; when it did not, the page scrolls.</returns>
    bool ScrollEditor(FormFieldState field, float deltaX, float deltaY) => false;

    /// <summary>
    /// Shows a select's options for the user to choose from: a click on it or a key asked for them, and no script refused.
    /// The choice goes to <see cref="WebPage.SetSelectedIndex"/>.
    /// </summary>
    /// <param name="field">The select.</param>
    /// <param name="bounds">The select's box, in CSS pixels from the viewport's top left.</param>
    void OpenOptions(FormFieldState field, DisplayRect bounds);
}

/// <summary>Where a field editor goes and how its text looks, in CSS pixels (the host multiplies by the zoom).</summary>
/// <param name="Bounds">The field's content box from the viewport's top left.</param>
/// <param name="Font">The field's font.</param>
/// <param name="Color">The text colour.</param>
/// <param name="Background">The field's background colour.</param>
/// <param name="IsMultiLine">Whether the field is a text area.</param>
/// <param name="IsPassword">Whether the field hides what is typed.</param>
/// <param name="LineHeight">The height of a line of the field's text.</param>
/// <param name="ScrollY">How far a text area's text is scrolled.</param>
public sealed record FieldEditorPlacement(
    DisplayRect Bounds,
    FontQuery Font,
    DisplayColor Color,
    DisplayColor Background,
    bool IsMultiLine,
    bool IsPassword = false,
    float LineHeight = 0,
    float ScrollY = 0
);

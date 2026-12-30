using System.Globalization;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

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

    /// <summary>
    /// Gets where a text field's selection starts, in UTF-16 units; equal to the end for a caret. The caret of a value that
    /// comes from the markup starts at 0, as in browsers.
    /// </summary>
    public int SelectionStart { get; internal set; }

    // How often a script set the selection, the one the field had included.
    internal int SelectionsAsked { get; set; }

    /// <summary>Gets where a text field's selection ends, in UTF-16 units.</summary>
    public int SelectionEnd { get; internal set; }

    /// <summary>Gets whether a checkbox or radio button is checked.</summary>
    public bool IsChecked { get; internal set; }

    /// <summary>
    /// Gets whether a checkbox shows a dash, neither checked nor not, as a script's <c>indeterminate</c> asks for. The next
    /// click ends it.
    /// </summary>
    public bool IsIndeterminate { get; internal set; }

    /// <summary>
    /// Gets a select's chosen option's index among <see cref="Options"/>, or -1 for none; the first chosen one's in a select
    /// that takes several.
    /// </summary>
    public int SelectedIndex
    {
        get
        {
            ReadStale();
            return _selectedIndex;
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

    // A read-only field takes the focus, the caret and a selection, but no edit and no editor. Nothing is typed into a
    // file input.
    internal bool IsReadOnly => IsText && (Element.HasAttribute("readonly") || TypedFields.IsFile(Element));

    // The readonly attribute, where it says something: a control that has it is not validated.
    internal bool IsReadOnlyText => IsText && !TypedFields.IsFile(Element) && Element.HasAttribute("readonly");

    // The user, not a script, gave the text its value: only then does its length count against it.
    internal bool IsUserEdited { get; set; }

    // The user committed a change or tried to submit the form: :user-valid and :user-invalid say so from then on.
    internal bool IsUserJudged { get; set; }

    // The states of the field that the selectors could tell when they were last asked; null when they were not.
    internal int? KnownStates { get; set; }

    internal bool IsText => Kind is FormFieldKind.TextField or FormFieldKind.TextArea;

    internal bool IsPassword => Element.GetAttributeValue("type")?.Equals("password", StringComparison.OrdinalIgnoreCase) == true;

    internal bool IsSelect => Kind is FormFieldKind.Select or FormFieldKind.ListBox;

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

    // A select's options or what is chosen of them changed: they are read again when next asked for, however many changes
    // came.
    internal bool IsStale => _optionsStale || _choiceStale;

    private string _value = "";
    private int _selectedIndex = -1;
    private IReadOnlyList<string> _options = [];
    private List<HtmlElement> _optionElements = [];
    private FieldOptions? _list;
    private bool _optionsStale;
    private bool _choiceStale;

    // What a select shows depends on; a change of either makes another state (see IsReshaped).
    private bool _isMultiple;
    private int _size;

    // The one selected option of a select that takes one. The options hold their own selectedness (OptionState), and in
    // such a select no other option's is set.
    private HtmlElement? _chosen;

    // While every option is being removed, what is chosen of those left does not matter.
    private bool _isEmptying;

    // Changes with a select's options and with what is chosen of them.
    internal long ChoiceVersion { get; private set; }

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
                field.Value = element.InnerText;
                break;
            case FormFieldKind.Select or FormFieldKind.ListBox:
                field._isMultiple = element.HasAttribute("multiple");
                field._size = ReplacedLayout.SizeAttribute(element, "size", 0);
                field._optionsStale = true;
                field.AskForReset(anySelected: true);
                break;
            case FormFieldKind.CheckBox or FormFieldKind.Radio:
                field.Value = element.GetAttributeValue("value") ?? "on";
                field.IsChecked = FormStates.IsChecked(element, SelectorContext.None);
                break;
            case FormFieldKind.Range:
                field.ReadRange();
                break;
            default:
                field.Value = field.Sanitize(element.GetAttributeValue("value") ?? "");
                break;
        }
        field.CommittedValue = field.Value;
        return field;
    }

    // The field's markup changed: an attribute of its own, or its content (null) or an option's. What that does to the
    // choice of a select comes through OptionsCame, OptionsLeft and SetSelected.
    internal void MarkupChanged(string? attribute)
    {
        switch (Kind)
        {
            case FormFieldKind.Select or FormFieldKind.ListBox:
                _optionsStale = true;
                ChoiceVersion++;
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
                if (attribute != "value")
                    Value = Format(Snap(value));
                else if (IsDirty)
                    Value = Format(value);
                return;
            case FormFieldKind.TextArea when attribute is null && !IsDirty:
            case FormFieldKind.TextField or FormFieldKind.Color when attribute == "value" && !IsDirty:
                KeepCaret(MarkupText());
                return;
            // Another type of text field, or one that takes several addresses, keeps the value as far as it is one of its own.
            case FormFieldKind.TextField when attribute is "type" or "multiple":
                KeepCaret(Sanitize(Value));
                return;
        }
    }

    private string MarkupText() =>
        Kind == FormFieldKind.TextArea ? Element.InnerText : Sanitize(Element.GetAttributeValue("value") ?? "");

    // What the field this element is after a change of type, size or multiple keeps of the one it was.
    internal void TakeOver(FormFieldState old)
    {
        IsFocused = old.IsFocused;
        IsIndeterminate = old.IsIndeterminate;
        if (IsSelect && old.IsSelect)
            ChoiceVersion += old.ChoiceVersion;
        else if (IsCheckable && old.IsCheckable)
            (IsChecked, IsCheckedDirty) = (old.IsChecked, old.IsCheckedDirty);
        else if (!IsSelect && !IsCheckable && !old.IsSelect && !old.IsCheckable)
        {
            IsDirty = old.IsDirty;
            (SelectionStart, SelectionEnd) = (old.SelectionStart, old.SelectionEnd);
            KeepCaret(Sanitize(old.Value));
        }
    }

    // A value that comes from the markup, whose caret is at its start until something moves it, or from the field's own.
    private void KeepCaret(string value)
    {
        CommittedValue = Value = value;
        SelectionStart = Math.Min(SelectionStart, value.Length);
        SelectionEnd = Math.Min(SelectionEnd, value.Length);
    }

    // A value set by a script or a form's reset: the caret goes to its end, and it is what `change` compares with.
    internal void SetText(string value)
    {
        if (value != Value)
        {
            Value = value;
            SelectionStart = SelectionEnd = value.Length;
        }
        CommittedValue = value;
    }

    // What a clone of the field's element has of it.
    internal void CopyFrom(FormFieldState field)
    {
        if (field.IsDirty)
        {
            IsDirty = true;
            KeepCaret(field.Value);
        }
        (IsChecked, IsCheckedDirty) = (field.IsChecked, field.IsCheckedDirty);
        IsIndeterminate = field.IsIndeterminate;
    }

    // The state the markup gives, as a form's reset does.
    internal void Reset()
    {
        IsDirty = IsCheckedDirty = IsUserEdited = IsUserJudged = false;
        switch (Kind)
        {
            case FormFieldKind.Select or FormFieldKind.ListBox:
                foreach (HtmlElement option in OptionState.OptionsOf(Element))
                    OptionState.Clear(option);
                AskForReset(anySelected: true);
                break;
            case FormFieldKind.CheckBox or FormFieldKind.Radio:
                MarkupChanged("checked");
                break;
            case FormFieldKind.Range:
                MarkupChanged("value");
                break;
            default:
                SetText(MarkupText());
                break;
        }
    }

    private void ReadStale()
    {
        if (_optionsStale)
        {
            _optionsStale = false;
            _optionElements = [.. OptionState.OptionsOf(Element)];
            _options = [.. _optionElements.Select(Label)];
            if (Kind == FormFieldKind.ListBox)
            {
                List<HtmlElement> options = _optionElements;
                _list = new FieldOptions(
                    _options,
                    [.. options.Select(o => FormStates.IsDisabled(o))],
                    i => OptionState.IsSelected(options[i])
                );
            }
            _choiceStale = true;
        }
        if (!_choiceStale)
            return;
        _choiceStale = false;
        SetIndex(
            _isMultiple ? _optionElements.FindIndex(OptionState.IsSelected)
            : _chosen is null ? -1
            : _optionElements.IndexOf(_chosen)
        );
    }

    private void SetIndex(int index)
    {
        _selectedIndex = index;
        _value = index >= 0 ? OptionValue(_optionElements[index]) : "";
    }

    // Selects (HTML §4.10.7, §4.10.10).

    // Whether the select takes another number of options, or shows them in another way, than when this state was made.
    internal bool IsReshaped(string attribute) =>
        attribute switch
        {
            "multiple" => _isMultiple != Element.HasAttribute("multiple"),
            "size" => _size != ReplacedLayout.SizeAttribute(Element, "size", 0),
            _ => false,
        };

    // Leaves the first selected option alone, as browsers do when the select begins or ceases to take several.
    internal void KeepFirst()
    {
        HtmlElement? first = null;
        foreach (HtmlElement option in OptionState.OptionsOf(Element))
        {
            Heap.Step();
            if (!OptionState.IsSelected(option))
                continue;
            if (first is null)
                OptionState.MarkDirty(first = option);
            else
                OptionState.Set(option, false);
        }
    }

    // The standard's "ask for a reset": of several selected options the last one stays, and a drop-down without one shows
    // its first enabled one.
    private void AskForReset(bool anySelected)
    {
        ChoiceVersion++;
        _choiceStale = true;
        if (_isMultiple)
            return;
        HtmlElement? chosen = null;
        HtmlElement? first = null;
        if (anySelected || Kind == FormFieldKind.Select)
            foreach (HtmlElement option in OptionState.OptionsOf(Element))
            {
                Heap.Step();
                if (OptionState.IsSelected(option))
                {
                    if (chosen is not null)
                        OptionState.Set(chosen, false);
                    chosen = option;
                }
                else if (first is null && !FormStates.IsDisabled(option))
                {
                    first = option;
                    if (!anySelected)
                        break;
                }
            }
        if (chosen is null && Kind == FormFieldKind.Select && first is not null)
            OptionState.Set(chosen = first, true);
        _chosen = chosen;
    }

    // An option or a group of them was put into the select; whether that changed what it shows.
    internal bool OptionsCame(HtmlElement added)
    {
        _optionsStale = true;
        ChoiceVersion++;
        if (_isMultiple)
            return false;
        HtmlElement? before = _chosen;
        bool enabled = false;
        foreach (HtmlElement option in added.LocalName == "option" ? [added] : OptionState.OptionsOf(added))
        {
            Heap.Step();
            enabled |= !FormStates.IsDisabled(option);
            // A selected newcomer takes the place of the chosen one.
            if (OptionState.IsSelected(option))
                SetSelected(option, true);
        }
        if (_chosen is null && enabled)
            AskForReset(anySelected: false);
        return !ReferenceEquals(before, _chosen);
    }

    // An option or a group of them was taken out, which keep what they are; whether that changed what the select shows.
    internal bool OptionsLeft(HtmlElement removed)
    {
        _optionsStale = true;
        ChoiceVersion++;
        if (_isMultiple || _chosen is not null && !IsOrHolds(removed, _chosen))
            return false;
        _chosen = null;
        if (!_isEmptying)
            AskForReset(anySelected: false);
        return true;
    }

    private static bool IsOrHolds(HtmlElement element, HtmlElement option)
    {
        for (HtmlElement? at = option; at is not null; at = at.ParentElement)
        {
            Heap.Step();
            if (at == element)
                return true;
        }
        return false;
    }

    // Takes every option out by an action that removes them all first and asks for a reset once.
    internal void Empty(Action remove)
    {
        _isEmptying = true;
        try
        {
            remove();
        }
        finally
        {
            _isEmptying = false;
        }
        if (!_isMultiple && _chosen is null)
            AskForReset(anySelected: false);
    }

    // Sets one option's selectedness; false when it was so.
    internal bool SetSelected(HtmlElement option, bool selected)
    {
        if (!_isMultiple && ReferenceEquals(option, _chosen) == selected)
        {
            OptionState.Set(option, selected);
            return false;
        }
        if (_isMultiple && OptionState.IsSelected(option) == selected)
            return false;
        OptionState.Set(option, selected);
        ChoiceVersion++;
        _choiceStale = true;
        if (_isMultiple)
            return true;
        if (selected && _chosen is not null)
            OptionState.Set(_chosen, false);
        _chosen = selected ? option : null;
        if (!selected && Kind == FormFieldKind.Select)
            AskForReset(anySelected: false);
        return !ReferenceEquals(_chosen, option) || selected;
    }

    // Chooses one option alone, or none (-1); false when that is what is chosen.
    internal bool Choose(int index)
    {
        ReadStale();
        HtmlElement? option = index >= 0 ? _optionElements[index] : null;
        bool changed = index != _selectedIndex;
        if (_isMultiple)
        {
            Heap.Step(_optionElements.Count);
            foreach (HtmlElement other in _optionElements)
                if (!ReferenceEquals(other, option) && OptionState.IsSelected(other))
                {
                    OptionState.Set(other, false);
                    changed = true;
                }
        }
        else if (changed && _chosen is not null)
            OptionState.Set(_chosen, false);
        if (option is not null)
        {
            OptionState.Set(option, true);
            OptionState.MarkDirty(option);
        }
        _chosen = _isMultiple ? null : option;
        if (changed)
        {
            SetIndex(index);
            ChoiceVersion++;
        }
        return changed;
    }

    // How long the characters typed into a select go on spelling one label.
    private static readonly TimeSpan TypingPause = TimeSpan.FromSeconds(1);

    private string _typed = "";
    private string? _repeated;
    private TimeSpan _typedAt;

    internal bool IsTypedInto(TimeSpan now) => _typed.Length > 0 && now - _typedAt <= TypingPause;

    // The option a typed character chooses, or null for none: the next one whose label starts with it, again each time the
    // same one is typed, or else the first from the chosen one on that starts with all that was typed.
    internal int? OptionTyped(string character, TimeSpan now)
    {
        if (!IsTypedInto(now))
            (_typed, _repeated) = ("", null);
        _typed += character;
        _typedAt = now;
        bool begins = _typed.Length == character.Length || character == _repeated;
        _repeated = begins ? character : null;
        string label = begins ? character : _typed;
        int count = Options.Count;
        Heap.Step(count);
        int from = Math.Max(0, SelectedIndex) + (begins ? 1 : 0);
        for (int i = 0; i < count; i++)
        {
            int at = (from + i) % count;
            if (Options[at].StartsWith(label, StringComparison.OrdinalIgnoreCase) && !FormStates.IsDisabled(_optionElements[at]))
                return at;
        }
        return null;
    }

    // How many options Page Up and Page Down pass in a drop-down, as in Chrome.
    private const int DropDownPage = 3;

    // The enabled option a key moves the choice to, or -1 for none; null for a key that moves none.
    internal int? OptionAt(string key)
    {
        int count = Options.Count;
        bool isList = Kind == FormFieldKind.ListBox;
        switch (key)
        {
            case "Home":
                return Enabled(-1, 1, 1);
            case "End":
                return Enabled(count, -1, 1);
            case "ArrowDown":
            case "ArrowRight" when !isList:
                return Enabled(SelectedIndex, 1, 1);
            case "ArrowUp":
            case "ArrowLeft" when !isList:
                return Enabled(SelectedIndex, -1, 1);
            case "PageDown" when !isList:
                return Enabled(SelectedIndex, 1, DropDownPage);
            case "PageUp" when !isList:
                return Enabled(SelectedIndex, -1, DropDownPage);
            case "PageDown":
                return Within(Math.Min(count - 1, SelectedIndex + ReplacedLayout.Rows(Element) - 1), -1);
            case "PageUp":
                return Within(Math.Max(0, SelectedIndex - ReplacedLayout.Rows(Element) + 1), 1);
            default:
                return null;
        }
        // The option at a place, or else the nearest enabled one on the way back to the chosen one.
        int Within(int index, int back)
        {
            for (int i = index; i >= 0 && i < count && i != SelectedIndex; i += back)
                if (!FormStates.IsDisabled(_optionElements[i]))
                    return i;
            return -1;
        }
        // The enabled option that many options on, or else the last one there is that way.
        int Enabled(int index, int direction, int options)
        {
            Heap.Step(count);
            int found = -1;
            for (int i = index + direction; i >= 0 && i < count; i += direction)
            {
                options--;
                if (FormStates.IsDisabled(_optionElements[i]))
                    continue;
                found = i;
                if (options <= 0)
                    break;
            }
            return found;
        }
    }

    private static bool IsHidden(HtmlElement element) =>
        element.GetAttributeValue("type")?.Equals("hidden", StringComparison.OrdinalIgnoreCase) == true;

    // A value as the field's kind and type keep it (HTML §4.10.5.1, the value sanitization algorithms).
    internal string Sanitize(string value)
    {
        switch (Kind)
        {
            case FormFieldKind.TextArea:
                return LineFeeds(value);
            case FormFieldKind.Range:
                return Format(Snap(ParseNumber(value) ?? (Minimum + Maximum) / 2));
            case FormFieldKind.Color:
                var reader = new CssValueReader(CssDeclarationParser.Components(value));
                (byte r, byte g, byte b, _) =
                    CssColorParser.Parse(reader) is CssAbsoluteColor color && reader.AtEnd ? color.Color.ToBytes() : default;
                return $"#{r:x2}{g:x2}{b:x2}";
            case FormFieldKind.TextField:
                break;
            default:
                return value;
        }
        string type = DomBindings.InputType(Element);
        if (DateFieldValue.Is(type))
            return DateFieldValue.Sanitize(type, value);
        return type switch
        {
            "number" => ParseNumber(value) is null ? "" : value,
            "url" => StripNewlines(value).Trim(DomBindings.AsciiWhitespace),
            "email" when Element.HasAttribute("multiple") => string.Join(
                ',',
                StripNewlines(value).Split(',').Select(address => address.Trim(DomBindings.AsciiWhitespace))
            ),
            "email" => StripNewlines(value).Trim(DomBindings.AsciiWhitespace),
            _ => StripNewlines(value),
        };
    }

    // HTML's rules for a valid floating-point number, which .NET's parser is wider than.
    internal static double? ParseNumber(string text) =>
        text.Length > 0
        && (char.IsAsciiDigit(text[0]) || text[0] is '-' or '.')
        && char.IsAsciiDigit(text[^1])
        && double.TryParse(
            text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out double value
        )
        && double.IsFinite(value)
            ? value
            : null;

    /// <summary>A text whose line breaks are all line feeds, as a text area's value has them.</summary>
    internal static string LineFeeds(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n');

    // A text input's value holds no line breaks (HTML §4.10.5.1.2).
    internal static string StripNewlines(string value) =>
        value.Contains('\n') || value.Contains('\r') ? value.Replace("\r", "").Replace("\n", "") : value;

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
        _stepBase = Number(Element.GetAttributeValue("min")) ?? Number(Element.GetAttributeValue("value")) ?? 0;
        double value = Number(Element.GetAttributeValue("value")) ?? Minimum + (Maximum - Minimum) / 2;
        Value = Format(Snap(value));
    }

    // Where the steps start (HTML §4.10.5.3.8), which can be outside the bounds.
    private double _stepBase;

    internal double RangeValue => double.Parse(Value, CultureInfo.InvariantCulture);

    // A range value clamped to [min, max] and to the nearest step within them; a tie goes away from where the steps start,
    // as browsers round it. The bound itself where no step is within them.
    internal double Snap(double value)
    {
        value = Math.Clamp(value, Minimum, Maximum);
        if (Step <= 0)
            return value;
        // A tie that binary fractions leave just short of one is one: 0.35 is 3.4999999999999996 steps of 0.1.
        double steps = Math.Round(Math.Round((value - _stepBase) / Step, 9), MidpointRounding.AwayFromZero);
        double snapped = _stepBase + steps * Step;
        // A step that only rounding puts past a bound is the bound's.
        double slack = Step * 1e-6;
        if (snapped > Maximum + slack)
            snapped -= Step;
        else if (snapped < Minimum - slack)
            snapped += Step;
        return snapped > Maximum + slack || snapped < Minimum - slack ? value : Math.Clamp(snapped, Minimum, Maximum);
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

    // The value of a number, a range or a date and time field a count of steps up, or down for a negative one (HTML
    // §4.10.5.4): on the steps from min, or else from the markup's value, and within min and max. The first step of a value
    // off them goes to the next one on them, as Chrome counts. Null when that changes nothing or there is none.
    internal string? Stepped(int count)
    {
        string type = DomBindings.InputType(Element);
        (decimal unit, decimal usual, decimal origin) = StepsOf(type);
        decimal? least = Read(Element.GetAttributeValue("min"));
        decimal? most = Read(Element.GetAttributeValue("max"));
        decimal from = least ?? Read(Element.GetAttributeValue("value")) ?? origin;
        if (type == "range")
        {
            least ??= 0;
            most = Math.Max(most ?? 100, least.Value);
        }
        else if (type == "time")
            (least, most) = (least ?? 0, most ?? 86_399_999);
        if (least > most || count == 0)
            return null;
        decimal value = Read(Value) ?? 0;
        bool up = count > 0;
        try
        {
            decimal step = (Exact(Element.GetAttributeValue("step")) is > 0 and var given ? given : usual) * unit;
            decimal steps = (value - from) / step;
            decimal next = from + ((up ? Math.Floor(steps) : Math.Ceiling(steps)) + count) * step;
            if (next < least)
                next = from + Math.Ceiling((least.Value - from) / step) * step;
            if (next > most)
                next = from + Math.Floor((most.Value - from) / step) * step;
            if (Value.Length > 0 && (up ? next <= value : next >= value))
                return null;
            string text = DateFieldValue.Is(type) ? DateFieldValue.Format(type, (double)next) : Plain(next);
            return text.Length > 0 ? text : null;
        }
        catch (OverflowException)
        {
            return null;
        }

        decimal? Read(string? text) => Exact(type, text);
    }

    // The unit of the step attribute, the step without one, and where steps start without a min or a value.
    private static (decimal Unit, decimal Usual, decimal Origin) StepsOf(string type) =>
        type switch
        {
            "date" => (86_400_000m, 1, 0),
            "week" => (604_800_000m, 1, -259_200_000m),
            "time" or "datetime-local" => (1000m, 60, 0),
            _ => (1m, 1, 0),
        };

    // The values on the steps around one that is between two of them, the one above only within max; null for a value on
    // them, or for no steps.
    internal (double Below, double? Above)? StepsAround()
    {
        string type = DomBindings.InputType(Element);
        string? given = Element.GetAttributeValue("step");
        if (Kind == FormFieldKind.Range || given?.Trim().Equals("any", StringComparison.OrdinalIgnoreCase) == true)
            return null;
        (decimal unit, decimal usual, decimal origin) = StepsOf(type);
        try
        {
            if (Exact(type, Value) is not { } value)
                return null;
            decimal step = (Exact(given) is > 0 and var own ? own : usual) * unit;
            decimal from =
                Exact(type, Element.GetAttributeValue("min")) ?? Exact(type, Element.GetAttributeValue("value")) ?? origin;
            decimal steps = (value - from) / step;
            decimal below = from + Math.Floor(steps) * step;
            if (below == value || Math.Abs(steps - Math.Round(steps)) < 1e-15m)
                return null;
            decimal above = below + step;
            return ((double)below, above > Exact(type, Element.GetAttributeValue("max")) ? null : (double)above);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static decimal? Exact(string type, string? text) =>
        text is null ? null
        : DateFieldValue.Is(type) ? (decimal?)DateFieldValue.Parse(type, text)
        : Exact(text);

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
/// text area takes focus, to move it with the field, to hide it while the field is out of view or covered, and to remove it when
/// the field loses focus; the editor passes its keys to
/// <see cref="WebPage.DispatchKey"/> before it acts on them, and reports the user's edits through
/// <see cref="WebPage.SetFieldValue"/> and <see cref="WebPage.SetFieldSelection"/>. A select's options are the host's to
/// show too.
/// </summary>
public interface IFieldEditorHost
{
    /// <summary>
    /// Lays an editor over a field, showing its value with the caret or selection the field holds. The page asks again for
    /// the field whose editor is open when the field moved or looks different, went out of view or came back, or a script changed
    /// its value, selection or scroll offset: the editor takes them over and stays.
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
/// <param name="Bounds">
/// The field's content box from the viewport's top left, that of a one-line field without its <c>text-indent</c>.
/// </param>
/// <param name="Font">The field's font.</param>
/// <param name="Color">The text colour.</param>
/// <param name="Background">The field's background colour.</param>
/// <param name="IsMultiLine">Whether the field is a text area.</param>
/// <param name="IsPassword">Whether the field hides what is typed.</param>
/// <param name="LineHeight">The height of a line of the field's text.</param>
/// <param name="ScrollY">How far a text area's text is scrolled.</param>
/// <param name="Align">How much of a line's free width lies before its text: 0 for text at the left, 0.5 centred, 1 at the right.</param>
/// <param name="LetterSpacing">The space after each character.</param>
/// <param name="TextTransform">
/// The field's <c>text-transform</c>, such as <c>uppercase</c>, which changes how the text looks and not the value.
/// </param>
/// <param name="IsHidden">
/// Whether the field's box is not wholly in view, or is covered. The page draws the field then; the editor shows nothing, and
/// keeps the keyboard, its caret and its undo history. An edit it reports brings the field into view.
/// </param>
public sealed record FieldEditorPlacement(
    DisplayRect Bounds,
    FontQuery Font,
    DisplayColor Color,
    DisplayColor Background,
    bool IsMultiLine,
    bool IsPassword = false,
    float LineHeight = 0,
    float ScrollY = 0,
    float Align = 0,
    float LetterSpacing = 0,
    string TextTransform = "none",
    bool IsHidden = false
);

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>What keeps a form control from being valid (HTML §4.10.20.1), in the order <c>ValidityState</c> lists them.</summary>
[Flags]
internal enum FieldFaults
{
    None = 0,
    ValueMissing = 1,
    TypeMismatch = 2,
    PatternMismatch = 4,
    TooLong = 8,
    TooShort = 16,
    RangeUnderflow = 32,
    RangeOverflow = 64,
    StepMismatch = 128,
    BadInput = 256,
    CustomError = 512,
}

/// <summary>A form control's constraints checked against its value, and what Chrome says about the first one it breaks.</summary>
internal static class FieldValidity
{
    // Of a value a message names.
    private const int ShownCharacters = 100;

    // The faults of the field's own value; a radio button's missing value is its group's to tell.
    internal static FieldFaults Of(FormFieldState field, FieldPatterns patterns, Action<int> step)
    {
        string type = TypeOf(field.Element);
        string value = field.Value;
        step(1 + (value.Length >> 6));
        FieldFaults faults = FieldFaults.None;
        if (
            FormStates.CanBeRequired(field.Element)
            && field.Element.HasAttribute("required")
            && !field.IsDisabled
            && !field.IsReadOnlyText
            && IsMissing(field)
        )
            faults |= FieldFaults.ValueMissing;
        if (!field.IsText || type == "file" || value.Length == 0)
            return faults;
        if (type == "number" && FormFieldState.ParseNumber(value) is null)
            return FieldFaults.BadInput;
        if (type == "email" ? AddressFault(field) is not null : type == "url" && WebAddress.Parse(value, null) is null)
            faults |= FieldFaults.TypeMismatch;
        if (TakesText(type))
        {
            if (field.IsUserEdited)
            {
                if (Length(field.Element, "maxlength") is { } most && value.Length > most)
                    faults |= FieldFaults.TooLong;
                if (Length(field.Element, "minlength") is { } least && value.Length < least)
                    faults |= FieldFaults.TooShort;
            }
            if (type != "textarea" && field.Element.GetAttributeValue("pattern") is { } pattern)
            {
                bool several = type == "email" && field.Element.HasAttribute("multiple");
                if (several ? !AllMatch(patterns, pattern, value, step) : !patterns.Matches(pattern, value, step))
                    faults |= FieldFaults.PatternMismatch;
            }
            return faults;
        }
        (double? min, double? max) = Bounds(field.Element, type);
        if (Number(type, value) is not { } number)
            return faults;
        if (IsReversed(type, min, max))
        {
            if (number < min && number > max)
                faults |= FieldFaults.RangeUnderflow | FieldFaults.RangeOverflow;
        }
        else
        {
            if (number < min)
                faults |= FieldFaults.RangeUnderflow;
            if (number > max)
                faults |= FieldFaults.RangeOverflow;
        }
        if (field.StepsAround() is not null)
            faults |= FieldFaults.StepMismatch;
        return faults;
    }

    private static bool AllMatch(FieldPatterns patterns, string pattern, string addresses, Action<int> step)
    {
        foreach (Range address in addresses.AsSpan().Split(','))
            if (!patterns.Matches(pattern, addresses[address], step))
                return false;
        return true;
    }

    // An input's type, or the name of another control.
    internal static string TypeOf(HtmlElement element) =>
        element.LocalName == "input" ? DomBindings.InputType(element) : element.LocalName;

    private static bool TakesText(string type) =>
        type is "text" or "search" or "tel" or "password" or "email" or "url" or "textarea";

    private static bool IsMissing(FormFieldState field) =>
        field.Kind switch
        {
            FormFieldKind.CheckBox => !field.IsChecked,
            FormFieldKind.Radio => false,
            FormFieldKind.Select or FormFieldKind.ListBox => field.SelectedIndex < 0 || IsPlaceholderChosen(field),
            _ => field.Value.Length == 0,
        };

    // The first option of a select that shows one, when it has no value: "Choose…" (HTML §4.10.7).
    private static bool IsPlaceholderChosen(FormFieldState field) =>
        field is { Kind: FormFieldKind.Select, SelectedIndex: 0 }
        && !field.Element.HasAttribute("multiple")
        && field.OptionElements[0] is { ParentElement.LocalName: "select" } option
        && FormFieldState.OptionValue(option).Length == 0;

    private static int? Length(HtmlElement element, string attribute) =>
        int.TryParse(element.GetAttributeValue(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out int length)
        && length >= 0
            ? length
            : null;

    private static double? Number(string type, string? text) =>
        text is null ? null
        : DateFieldValue.Is(type) ? DateFieldValue.Parse(type, text)
        : FormFieldState.ParseNumber(text);

    internal static bool HasRange(string type) => type is "number" or "range" || DateFieldValue.Is(type);

    internal static (double? Min, double? Max) Bounds(HtmlElement element, string type) =>
        (Number(type, element.GetAttributeValue("min")), Number(type, element.GetAttributeValue("max")));

    // Times from the evening to the morning: a time after the one or before the other is between them.
    private static bool IsReversed(string type, double? min, double? max) => type == "time" && min > max;

    /// <summary>Chrome's words for the first fault, in English; empty for none.</summary>
    internal static string Message(FormFieldState field, FieldFaults faults, string? customError)
    {
        string type = TypeOf(field.Element);
        if (customError is not null)
            return customError;
        if (faults.HasFlag(FieldFaults.BadInput))
            return "Please enter a number.";
        if (faults.HasFlag(FieldFaults.ValueMissing))
            return field.Kind switch
            {
                FormFieldKind.CheckBox => "Please check this box if you want to proceed.",
                FormFieldKind.Radio => "Please select one of these options.",
                FormFieldKind.Select or FormFieldKind.ListBox => "Please select an item in the list.",
                _ => type == "file" ? "Please select a file." : "Please fill out this field.",
            };
        if (faults.HasFlag(FieldFaults.TypeMismatch))
            return type == "url" ? "Please enter a URL." : AddressFault(field) ?? "";
        if (faults.HasFlag(FieldFaults.PatternMismatch))
            return "Please match the requested format.";
        int length = field.Value.Length;
        if (faults.HasFlag(FieldFaults.TooLong))
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Please shorten this text to {Length(field.Element, "maxlength")} characters or less (you are currently using {Characters(length)})."
            );
        if (faults.HasFlag(FieldFaults.TooShort))
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Please lengthen this text to {Length(field.Element, "minlength")} characters or more (you are currently using {Characters(length)})."
            );
        if ((faults & (FieldFaults.RangeUnderflow | FieldFaults.RangeOverflow)) != 0)
            return RangeMessage(field, type, faults);
        if (!faults.HasFlag(FieldFaults.StepMismatch) || field.StepsAround() is not var (below, above))
            return "";
        string first = Shown(field, type, below);
        return above is { } next && Shown(field, type, next) is var second && second != first
            ? $"Please enter a valid value. The two nearest valid values are {first} and {second}."
            : $"Please enter a valid value. The nearest valid value is {first}.";
    }

    private static string Characters(int count) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} character{(count == 1 ? "" : "s")}");

    private static string RangeMessage(FormFieldState field, string type, FieldFaults faults)
    {
        (double? min, double? max) = Bounds(field.Element, type);
        string least = min is { } a ? Shown(field, type, a) : "";
        string most = max is { } b ? Shown(field, type, b) : "";
        bool isDate = DateFieldValue.Is(type);
        if (min > max)
            return type == "time" ? $"Value must be between {least} and {most}."
                : isDate ? $"Minimum date ({least}) must come before Maximum date ({most})."
                : $"Minimum value ({least}) must be less than the maximum value ({most}).";
        if (min == max)
            return $"Value must be {least}.";
        return (faults.HasFlag(FieldFaults.RangeUnderflow), isDate) switch
        {
            (true, true) => $"Value must be {least} or later.",
            (true, false) => $"Value must be greater than or equal to {least}.",
            (false, true) => $"Value must be {most} or earlier.",
            _ => $"Value must be less than or equal to {most}.",
        };
    }

    // A number, or a date and time as an English page's field shows it.
    private static string Shown(FormFieldState field, string type, double value)
    {
        if (!DateFieldValue.Is(type))
            return NumberFormatter.ToString(value);
        string text = DateFieldValue.Format(type, value);
        if (text.Length == 0)
            return text;
        if (type == "month")
            return $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(Two(text, text.Length - 2))} {text[..^3]}";
        if (type == "week")
            return $"Week {text[^2..]}, {text[..^4]}";
        int split = type == "time" ? 0 : text.IndexOf('T') + 1;
        string date = type == "time" ? "" : DateText(split > 0 ? text[..(split - 1)] : text);
        return type == "date" ? date
            : date.Length > 0 ? $"{date}, {TimeText(field, text[split..])}"
            : TimeText(field, text);
    }

    private static int Two(string text, int at) => ((text[at] - '0') * 10) + text[at + 1] - '0';

    private static string DateText(string text) => $"{text[^5..^3]}/{text[^2..]}/{text[..^6]}";

    private static string TimeText(FormFieldState field, string text)
    {
        int hour = Two(text, 0);
        string half = hour < 12 ? "AM" : "PM";
        // The seconds show where the steps are not whole minutes.
        bool hasSeconds =
            FormFieldState.ParseNumber(field.Element.GetAttributeValue("step") ?? "") is > 0 and var step && step % 60 != 0;
        string seconds =
            !hasSeconds ? ""
            : text.Length > 5 ? text[5..8]
            : ":00";
        return string.Create(CultureInfo.InvariantCulture, $"{(hour + 11) % 12 + 1}:{text[3..5]}{seconds}\u202F{half}");
    }

    private static string? AddressFault(FormFieldState field)
    {
        if (!field.Element.HasAttribute("multiple"))
            return AddressFault(field.Value);
        foreach (Range address in field.Value.AsSpan().Split(','))
            if (AddressFault(field.Value[address]) is { } fault)
                return fault;
        return null;
    }

    // HTML §4.10.5.1.5's valid address, which takes a domain in any script; null for one.
    private static string? AddressFault(string address)
    {
        const string Local = ".!#$%&'*+/=?^_`{|}~-";
        if (address.Length == 0)
            return "Please enter a non-empty email address.";
        int at = address.IndexOf('@');
        if (at < 0)
            return $"Please include an '@' in the email address. '{Cut(address)}' is missing an '@'.";
        if (at == 0)
            return $"Please enter a part followed by '@'. '{Cut(address)}' is incomplete.";
        if (at + 1 == address.Length)
            return $"Please enter a part following '@'. '{Cut(address)}' is incomplete.";
        foreach (char c in address.AsSpan(0, at))
            if (!char.IsAsciiLetterOrDigit(c) && !Local.Contains(c))
                return $"A part followed by '@' should not contain the symbol '{c}'.";
        ReadOnlySpan<char> domain = address.AsSpan(at + 1);
        foreach (char c in domain)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-') && c < 0x80)
                return $"A part following '@' should not contain the symbol '{c}'.";
        if (domain[0] == '.' || domain[^1] == '.' || domain.IndexOf("..") >= 0)
            return $"'.' is used at a wrong position in '{Cut(domain.ToString())}'.";
        foreach (Range label in domain.Split('.'))
            if (domain[label] is ['-', ..] or [.., '-'] || domain[label].Length > 63)
                return "Please enter an email address.";
        return null;
    }

    private static string Cut(string text) =>
        text.Length <= ShownCharacters ? text
        : char.IsHighSurrogate(text[ShownCharacters - 1]) ? $"{text[..(ShownCharacters - 1)]}\u2026"
        : $"{text[..ShownCharacters]}\u2026";
}

/// <summary>
/// The <c>pattern</c> attributes of a page's fields, built once each: at most a fixed number is kept, and a pattern matches
/// in linear time where .NET can do that, else within a time.
/// </summary>
internal sealed class FieldPatterns
{
    private const int Kept = 64;
    private const int MaxLength = 2048;

    // What building one costs beside a selector's match.
    private const int StepsToBuild = 512;

    private static readonly TimeSpan MatchTime = TimeSpan.FromMilliseconds(100);

    private readonly Dictionary<(string Pattern, bool IsPlain), Regex?> _built = [];

    // A pattern that is no regular expression matches everything, and so does one that took too long once.
    internal bool Matches(string pattern, string value, Action<int> step)
    {
        if (pattern.Length > MaxLength)
            return true;
        // Only a pattern or a text with characters beyond the first plane needs `u`, which .NET matches by looking behind.
        bool isPlain = !value.Any(char.IsSurrogate);
        if (!_built.TryGetValue((pattern, isPlain), out Regex? regex))
        {
            step(StepsToBuild + (pattern.Length * 4));
            if (_built.Count >= Kept)
                _built.Clear();
            _built[(pattern, isPlain)] = regex = Build(pattern, isPlain);
        }
        if (regex is null)
            return true;
        step(1 + (value.Length >> 2));
        try
        {
            return regex.IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            // Not tried again, and enough steps for whoever counts them to read the clock.
            _built[(pattern, isPlain)] = null;
            step(1 << 16);
            return true;
        }
    }

    // The attribute as the pattern of a u expression that means the same, though it is one of v (HTML §4.10.5.3.6); null for
    // one v refuses, as of a class with an unescaped hyphen that makes no range, and for the sets of v itself.
    private static string? WithoutSets(string pattern)
    {
        var text = new StringBuilder(pattern.Length);
        bool inClass = false;
        // Within a class: whether a range may start at the last character, and whether the next one ends a range.
        bool mayStart = false;
        bool ends = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            char next = i + 1 < pattern.Length ? pattern[i + 1] : '\0';
            if (c == '\\')
            {
                // v escapes any of these in a class, and u only what means something in an expression.
                if (!(inClass && "&!#%,:;<=>@`~".Contains(next)))
                    text.Append(c);
                int last = i + 1;
                if (next is 'p' or 'P' or 'u' && i + 2 < pattern.Length && pattern[i + 2] == '{')
                    last = pattern.IndexOf('}', i);
                if (last < 0 || last >= pattern.Length)
                    return null;
                text.Append(pattern, i + 1, last - i);
                i = last;
                (mayStart, ends) = (!ends && !"dDsSwWpP".Contains(next), false);
                continue;
            }
            text.Append(c);
            if (!inClass)
            {
                inClass = c == '[';
                (mayStart, ends) = (false, false);
                if (!inClass || next != '^')
                    continue;
                text.Append(next);
                i++;
            }
            else if (c == ']')
                inClass = false;
            else if (c == '-')
            {
                if (!mayStart || next is ']' or '-')
                    return null;
                (mayStart, ends) = (false, true);
            }
            else if ("()[{}/|".Contains(c) || c == next && "&!#$%*+,.:;<=>?@^`~".Contains(c))
                return null;
            else
                (mayStart, ends) = (!ends, false);
        }
        return text.ToString();
    }

    private static Regex? Build(string source, bool isPlain)
    {
        if (WithoutSets(source) is not { } pattern)
            return null;
        string whole;
        try
        {
            // The attribute has to be one by itself: a)(b is not.
            RegExpTranslator.Parse(pattern, "u");
            isPlain =
                isPlain
                && !pattern.Contains("\\p")
                && !pattern.Contains("\\P")
                && !pattern.Contains("\\u{")
                && !pattern.Any(char.IsSurrogate);
            RegExpTranslator parsed = RegExpTranslator.Parse($"^(?:{pattern})$", isPlain ? "" : "u");
            if (!parsed.IsTranslatable)
                return null;
            whole = parsed.Translate().Pattern;
        }
        catch (Exception e) when (e is RegExpTranslator.InvalidPatternException or JsException)
        {
            return null;
        }
        try
        {
            return new Regex(whole, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTime);
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException)
        {
            // It looks around itself or refers back, which only backtracking matches.
        }
        try
        {
            return new Regex(whole, RegexOptions.CultureInvariant, MatchTime);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

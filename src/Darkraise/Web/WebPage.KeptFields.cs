using System.Runtime.InteropServices;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>What the user or a script made of a form field of a document that was left.</summary>
/// <param name="Value">The value of a text field or a range; null while it is the markup's.</param>
/// <param name="IsChecked">Whether a checkbox or radio button is checked; null while that is the markup's.</param>
/// <param name="Chosen">The places of a select's chosen options; null while they are the markup's.</param>
internal sealed record KeptField(string? Value, bool? IsChecked, int[]? Chosen);

/// <summary>Names a field of a document as long as its markup stays: the how manieth it is of its name.</summary>
internal readonly record struct KeptFieldKey(string Type, string Name, int Index)
{
    public long Bytes => 2L * (Type.Length + Name.Length) + 64;
}

/// <summary>
/// Marks an input that was of type password once: a button that shows the password gives it another type, and what is in it
/// stays one.
/// </summary>
internal static class PasswordMark
{
    // Beside the marks of OptionState.
    private const byte WasPassword = 8;

    public static bool IsSet(HtmlElement element) => element.LocalName == "input" && (element.RuntimeFlags & WasPassword) != 0;

    public static void Set(HtmlElement element)
    {
        if (element.LocalName == "input")
            element.RuntimeFlags |= WasPassword;
    }
}

// A document that comes back through the history has its fields as they were left, before its scripts run, as in Chrome. A
// password is not kept, whatever type its field has now, nor a field with autocomplete=off, nor anything of a page whose
// server forbids to keep it. A page of another origin that the address leads to since gets nothing (HistoryDocument.IsOf).
public sealed partial class WebPage
{
    private void KeepFields(Load page)
    {
        var kept = new Dictionary<KeptFieldKey, KeptField>();
        if (!page.IsUnkept && _fields.Any())
            foreach ((KeptFieldKey key, HtmlElement element) in KeptFieldsOf(page.Document))
                if (_fields.TryGetValue(element, out FormFieldState? field) && KeptOf(field) is { } state)
                    kept[key] = state;
        page.Entry.Document.Fields = kept;
        _history.Trim();
    }

    private void RestoreFields(Load page)
    {
        Dictionary<KeptFieldKey, KeptField> kept = page.Entry.Document.Fields;
        if (kept.Count == 0)
            return;
        foreach ((KeptFieldKey key, HtmlElement element) in KeptFieldsOf(page.Document))
        {
            if (!kept.TryGetValue(key, out KeptField? state) || FieldOf(element) is not { } field)
                continue;
            if (state.Value is { } value && !field.IsSelect && !field.IsCheckable)
            {
                field.SetText(value);
                field.IsDirty = true;
            }
            if (state.IsChecked is { } isChecked && field.IsCheckable)
                SetCheckedByScript(field, isChecked);
            if (state.Chosen is { } chosen && field.IsSelect)
                for (int i = 0; i < field.OptionElements.Count; i++)
                {
                    HtmlElement option = field.OptionElements[i];
                    field.SetSelected(option, chosen.Contains(i));
                    OptionState.MarkDirty(option);
                }
        }
    }

    private static KeptField? KeptOf(FormFieldState field) =>
        field.IsSelect
            ? field.OptionElements.Any(OptionState.IsDirty)
                ? new KeptField(
                    null,
                    null,
                    [.. field.OptionElements.Index().Where(at => OptionState.IsSelected(at.Item)).Select(at => at.Index)]
                )
                : null
            : field.IsCheckable
                ? field.IsCheckedDirty || field.IsChecked != field.Element.HasAttribute("checked")
                    ? new KeptField(null, field.IsChecked, null)
                    : null
                : field.IsDirty
                    ? new KeptField(field.Value, null, null)
                    : null;

    private static IEnumerable<(KeptFieldKey Key, HtmlElement Element)> KeptFieldsOf(HtmlDocument document)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (HtmlElement element in document.DescendantElements())
        {
            if (element.LocalName is not ("input" or "textarea" or "select"))
                continue;
            // Those that are left out count too, and whatever their type is: a script may give a field another one, which the
            // field of the markup that comes back does not have yet.
            string name = element.GetAttributeValue("name") ?? "";
            int index = CollectionsMarshal.GetValueRefOrAddDefault(counts, name, out _)++;
            string type = element.LocalName == "input" ? DomBindings.InputType(element) : element.LocalName;
            if (
                type is "password" or "file"
                || PasswordMark.IsSet(element)
                || IsOff(element)
                || DomBindings.FormOf(element) is { } form && IsOff(form)
            )
                continue;
            yield return (new KeptFieldKey(type, name, index), element);
        }
    }

    private static bool IsOff(HtmlElement element) =>
        "off".Equals(element.GetAttributeValue("autocomplete")?.Trim(), StringComparison.OrdinalIgnoreCase);
}

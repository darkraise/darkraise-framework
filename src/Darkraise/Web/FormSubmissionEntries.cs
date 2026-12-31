using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>A name and a value that a form sends: a text, or a file with its name as the value.</summary>
internal readonly record struct FormEntry(string Name, string Value, FormFile? File = null);

/// <summary>What a form sends of a file beside its name.</summary>
internal sealed record FormFile(string Type, ReadOnlyMemory<byte> Bytes);

/// <summary>What a form's entries are read from beside its markup.</summary>
internal sealed class FormEntrySource
{
    internal required Func<HtmlElement, FormFieldState?> FieldOf { get; init; }

    // Only a text area with wrap=hard asks for it.
    internal required Func<DocumentLayout?> Layout { get; init; }

    // What a hidden _charset_ field sends.
    internal string Charset { get; init; } = "UTF-8";

    // Where in an image button it was clicked.
    internal (int X, int Y) ClickedAt { get; init; }
}

/// <summary>The entry list of a form (HTML §4.10.22.4), before its <c>formdata</c> event, as Chrome makes it.</summary>
internal static class FormSubmissionEntries
{
    // Those a text area's lines end at.
    private const string LineEnds = "\r\n\f\u0085\u2028\u2029";

    private static readonly FormFile NoFile = new("application/octet-stream", ReadOnlyMemory<byte>.Empty);

    internal static List<FormEntry> Of(HtmlElement form, HtmlElement? submitter, FormEntrySource source)
    {
        var entries = new List<FormEntry>();
        var direction = new FormSubmissionDirection();
        HtmlNode root = DomBindings.RootOf(form);
        List<HtmlElement> controls = [.. DomBindings.Elements(root).Where(DomBindings.IsListed)];
        Dictionary<string, HtmlElement>? named = RadioGroups.NamedBy(root, controls);
        var around = new Dictionary<HtmlElement, HtmlElement?>(ReferenceEqualityComparer.Instance);
        foreach (HtmlElement control in controls)
        {
            Heap.Step();
            if (ReferenceEquals(RadioGroups.FormOf(control, named, around), form) && !FormStates.IsDisabled(control))
                Add(control);
        }
        return entries;

        void Add(HtmlElement control)
        {
            bool submits = ReferenceEquals(control, submitter);
            string name = control.GetAttributeValue("name") ?? "";
            if (control.IsFormAssociated)
            {
                foreach (FormEntry entry in DomBindings.FormValueOf(control))
                {
                    Heap.Step();
                    if (entry.Name.Length > 0)
                        entries.Add(entry);
                    else if (name.Length > 0)
                        entries.Add(entry with { Name = name });
                }
                return;
            }
            if (submits && FormControls.IsImageButton(control))
            {
                string prefix = name.Length == 0 ? "" : name + ".";
                Put(prefix + "x", source.ClickedAt.X.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Put(prefix + "y", source.ClickedAt.Y.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return;
            }
            if (name.Length == 0)
                return;
            switch (control.LocalName)
            {
                case "select":
                    foreach (HtmlElement option in source.FieldOf(control)?.OptionElements.Where(OptionState.IsSelected) ?? [])
                    {
                        Heap.Step();
                        if (!FormStates.IsDisabled(option))
                            Put(name, FormFieldState.OptionValue(option));
                    }
                    break;
                case "textarea":
                    string text = source.FieldOf(control)?.Value ?? "";
                    Put(name, IsHardWrapped(control) ? HardWrapped(control, text) : text);
                    PutDirection(control, text);
                    break;
                case "button" when submits:
                    Put(name, control.GetAttributeValue("value") ?? "");
                    break;
                case "input":
                    AddInput(control, name, submits);
                    break;
            }
        }

        void AddInput(HtmlElement control, string name, bool submits)
        {
            string type = DomBindings.InputType(control);
            switch (type)
            {
                case "button" or "reset" or "image":
                    break;
                case "submit":
                    if (!submits)
                        break;
                    string label = ReplacedLayout.ButtonLabel(control)!;
                    PutDirection(control, label);
                    Put(name, label);
                    break;
                case "checkbox" or "radio":
                    if (source.FieldOf(control) is { IsChecked: true })
                        Put(name, control.GetAttributeValue("value") ?? "on");
                    break;
                case "file":
                    // The page has no way to choose a file: it sends what a field without one does.
                    entries.Add(new FormEntry(WellFormed(name), "", NoFile));
                    break;
                case "hidden" when name.Equals("_charset_", StringComparison.OrdinalIgnoreCase):
                    Put(name, source.Charset);
                    break;
                default:
                    string value = source.FieldOf(control)?.Value ?? control.GetAttributeValue("value") ?? "";
                    Put(name, value);
                    if (type is "hidden" or "text" or "search" or "tel" or "url" or "email" or "password")
                        PutDirection(control, value);
                    break;
            }
        }

        void PutDirection(HtmlElement control, string value)
        {
            if (control.GetAttributeValue("dirname") is { } name)
                Put(name, direction.IsRightToLeft(control, value) ? "rtl" : "ltr");
        }

        void Put(string name, string value)
        {
            Heap.Allocate(3 * IntPtr.Size);
            entries.Add(new FormEntry(WellFormed(name), WellFormed(value)));
        }

        string HardWrapped(HtmlElement area, string text)
        {
            if (
                source.Layout() is not { } layout
                || layout.ScrollerOf(area) is not { Replaced: ReplacedKind.TextArea } box
                || text.Length == 0
            )
                return text;
            FieldLines lines = layout.LinesOf(box, text);
            var wrapped = new System.Text.StringBuilder(text.Length);
            int written = 0;
            for (int i = 1; lines[i] is { } line; i++)
            {
                Heap.Step();
                wrapped.Append(text, written, line.Start - written);
                written = line.Start;
                if (!LineEnds.Contains(text[written - 1]))
                    wrapped.Append('\n');
            }
            Heap.Allocate(Heap.StringBytes(wrapped.Length + text.Length - written));
            return wrapped.Append(text, written, text.Length - written).ToString();
        }
    }

    // A text whose lone surrogates are replaced (Web IDL's USVString).
    internal static string WellFormed(string text)
    {
        Heap.StepText(text.Length);
        foreach (char c in text)
            if (char.IsSurrogate(c))
            {
                Heap.Allocate(Heap.StringBytes(text.Length));
                return System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(text));
            }
        return text;
    }

    private static bool IsHardWrapped(HtmlElement area) =>
        area.GetAttributeValue("wrap")?.Equals("hard", StringComparison.OrdinalIgnoreCase) == true;
}

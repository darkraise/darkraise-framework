using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>
/// The controls of each form of a document, found for all of them in one pass: a selector asks every form whether it is
/// valid, and every button whether it is its form's default one.
/// </summary>
internal sealed class FormControls
{
    private static readonly List<HtmlElement> None = [];

    private readonly Dictionary<HtmlElement, List<HtmlElement>> _controls = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HtmlElement, HtmlElement> _defaults = new(ReferenceEqualityComparer.Instance);

    internal FormControls(HtmlDocument document)
    {
        Document = document;
        List<HtmlElement> controls = [.. DomBindings.Elements(document).Where(DomBindings.IsListed)];
        Dictionary<string, HtmlElement>? named = RadioGroups.NamedBy(document, controls);
        var around = new Dictionary<HtmlElement, HtmlElement?>(ReferenceEqualityComparer.Instance);
        foreach (HtmlElement control in controls)
        {
            if (RadioGroups.FormOf(control, named, around) is not { } form)
                continue;
            if (!_controls.TryGetValue(form, out List<HtmlElement>? own))
                _controls[form] = own = [];
            // form.elements has no image buttons.
            if (!IsImageButton(control))
                own.Add(control);
            if (Submits(control))
                _defaults.TryAdd(form, control);
        }
    }

    internal HtmlDocument Document { get; }

    internal List<HtmlElement> Of(HtmlElement form) => _controls.GetValueOrDefault(form) ?? None;

    // The button that Enter in a field of the form clicks.
    internal HtmlElement? DefaultOf(HtmlElement form) => _defaults.GetValueOrDefault(form);

    internal static bool Submits(HtmlElement element) =>
        element.LocalName == "button"
            ? DomBindings.ButtonType(element) == "submit"
            : element.LocalName == "input" && DomBindings.InputType(element) is "submit" or "image";

    internal static bool IsImageButton(HtmlElement element) =>
        element.LocalName == "input" && DomBindings.InputType(element) == "image";
}

using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Constraint validation (HTML §4.10.20) and the pseudo-classes that tell its results.
public sealed partial class WebPage
{
    private static readonly PseudoClass[] FieldStates =
    [
        PseudoClass.PlaceholderShown,
        PseudoClass.Indeterminate,
        PseudoClass.Valid,
        PseudoClass.Invalid,
        PseudoClass.UserValid,
        PseudoClass.UserInvalid,
        PseudoClass.InRange,
        PseudoClass.OutOfRange,
    ];

    private readonly FieldPatterns _patterns = new();

    // Whether a control is a candidate for validation: neither disabled nor read-only, and no button but one that submits.
    private bool WillValidate(HtmlElement element)
    {
        bool isCandidate = element.LocalName switch
        {
            "input" => DomBindings.InputType(element) is not ("hidden" or "button" or "reset" or "image"),
            "button" => DomBindings.ButtonType(element) == "submit",
            "select" or "textarea" => true,
            _ => false,
        };
        if (!isCandidate || FormStates.IsDisabled(element, _current?.Styles.Context) || FieldOf(element)?.IsReadOnlyText == true)
            return false;
        for (HtmlElement? e = element.ParentElement; e is not null; e = e.ParentElement)
        {
            _meter.Step(1);
            if (e.LocalName == "datalist")
                return false;
        }
        return true;
    }

    private string? CustomErrorOf(HtmlElement element) => _current?.Scripting?.Dom.CustomErrorOf(element);

    private FieldFaults FaultsOf(HtmlElement element)
    {
        FieldFaults faults = CustomErrorOf(element) is null ? FieldFaults.None : FieldFaults.CustomError;
        if (FieldOf(element) is not { } field)
            return faults;
        faults |= FieldValidity.Of(field, _patterns, _meter.Step);
        if (field.Kind == FormFieldKind.Radio && IsGroupMissing(field))
            faults |= FieldFaults.ValueMissing;
        return faults;
    }

    // One button of the group that has to be chosen makes that of them all, when none is.
    private bool IsGroupMissing(FormFieldState radio)
    {
        if (!RadioGroups.IsGrouped(radio.Element))
            return false;
        bool isRequired = false;
        foreach (HtmlElement other in RadiosOf(DomBindings.RootOf(radio.Element)).Of(radio.Element))
        {
            _meter.Step(1);
            if (FieldOf(other)!.IsChecked)
                return false;
            isRequired |= other.HasAttribute("required");
        }
        return isRequired;
    }

    private string ValidationMessage(HtmlElement element) =>
        !WillValidate(element) ? ""
        : FieldOf(element) is { } field ? FieldValidity.Message(field, FaultsOf(element), CustomErrorOf(element))
        : CustomErrorOf(element) ?? "";

    // Null for what is neither: an element that is no control, or a control that is not validated. A form and a fieldset are
    // as their controls are.
    private bool? IsValid(HtmlElement element)
    {
        if (element.LocalName is "form" or "fieldset")
            return !ControlsIn(element).Exists(control => WillValidate(control) && FaultsOf(control) != FieldFaults.None);
        return WillValidate(element) ? FaultsOf(element) == FieldFaults.None : null;
    }

    private List<HtmlElement> ControlsIn(HtmlElement container)
    {
        if (container.LocalName == "form")
            return [.. DomBindings.Controls(container).Cast<HtmlElement>()];
        var controls = new List<HtmlElement>();
        foreach (HtmlNode node in container.Descendants())
        {
            _meter.Step(1);
            if (node is HtmlElement { LocalName: "input" or "select" or "textarea" or "button" } control)
                controls.Add(control);
        }
        return controls;
    }

    private bool HasFieldStateNow(HtmlElement element, PseudoClass state) =>
        state switch
        {
            PseudoClass.PlaceholderShown => FieldOf(element) is { IsText: true, Value.Length: 0 }
                && element.HasAttribute("placeholder")
                && FieldValidity.TypeOf(element) is not "file" and var type
                && !DateFieldValue.Is(type),
            PseudoClass.Valid => IsValid(element) == true,
            PseudoClass.Invalid => IsValid(element) == false,
            PseudoClass.UserValid => FieldOf(element) is { IsUserJudged: true } && IsValid(element) == true,
            PseudoClass.UserInvalid => FieldOf(element) is { IsUserJudged: true } && IsValid(element) == false,
            PseudoClass.InRange => IsInRange(element) == true,
            PseudoClass.OutOfRange => IsInRange(element) == false,
            PseudoClass.Default => IsDefault(element),
            _ => IsIndeterminateNow(element),
        };

    // Null for a field without a range.
    private bool? IsInRange(HtmlElement element)
    {
        if (element.LocalName != "input" || FieldValidity.TypeOf(element) is var type && !FieldValidity.HasRange(type))
            return null;
        if (!WillValidate(element) || FieldOf(element) is not { } field)
            return null;
        if (field.Kind == FormFieldKind.Range || field.Value.Length == 0)
            return true;
        if (FieldValidity.Bounds(element, type) is (null, null))
            return null;
        return (FaultsOf(element) & (FieldFaults.RangeUnderflow | FieldFaults.RangeOverflow)) == 0;
    }

    // What the markup chose, and the button that Enter in a form's field clicks.
    private static bool IsDefault(HtmlElement element)
    {
        if (element.LocalName == "option")
            return element.HasAttribute("selected");
        if (element.LocalName == "input" && DomBindings.InputType(element) is "checkbox" or "radio")
            return element.HasAttribute("checked");
        return Submits(element)
            && DomBindings.FormOf(element) is { } form
            && DomBindings.Controls(form).Find(control => Submits((HtmlElement)control)) == element;
    }

    private static bool Submits(HtmlElement element) =>
        element.LocalName == "button"
            ? DomBindings.ButtonType(element) == "submit"
            : element.LocalName == "input" && DomBindings.InputType(element) == "submit";

    // A field's value, choice or constraints may have changed: what a selector can tell of that is styled again, on the field
    // and on the forms and fieldsets around it, and nothing where no selector asks or the answer is the same.
    private void FieldStatesChanged(FormFieldState field)
    {
        if (_current is not { } page)
            return;
        if (!page.Styles.ReadsFieldStates)
        {
            field.KnownStates = null;
            return;
        }
        if (field.Kind == FormFieldKind.Radio)
            foreach (FormFieldState other in Group(field))
                CompareStates(page, other);
        else
            CompareStates(page, field);
    }

    private void CompareStates(Load page, FormFieldState field)
    {
        int states = 0;
        for (int i = 0; i < FieldStates.Length; i++)
            if (HasFieldStateNow(field.Element, FieldStates[i]))
                states |= 1 << i;
        if (field.KnownStates == states)
            return;
        field.KnownStates = states;
        page.Styles.FieldStateChanged(field.Element);
        if (DomBindings.FormOf(field.Element) is { } form)
            page.Styles.FieldStateChanged(form);
        for (HtmlElement? e = field.Element.ParentElement; e is not null; e = e.ParentElement)
            if (e.LocalName == "fieldset")
                page.Styles.FieldStateChanged(e);
    }

    private void CustomErrorChanged(Load page, HtmlElement element)
    {
        if (FieldOf(element) is { } field)
            FieldStatesChanged(field);
        else
        {
            page.Styles.FieldStateChanged(element);
            if (DomBindings.FormOf(element) is { } form)
                page.Styles.FieldStateChanged(form);
        }
    }

    // Tells each control that is not valid so, by an event; with report, the first whose event no script took gets the focus.
    private bool CheckValidity(Load page, HtmlElement element, bool report)
    {
        List<HtmlElement> controls = element.LocalName is "form" or "fieldset" ? ControlsIn(element) : [element];
        List<HtmlElement> invalid = controls.FindAll(control => WillValidate(control) && FaultsOf(control) != FieldFaults.None);
        HtmlElement? first = null;
        foreach (HtmlElement control in invalid)
        {
            if (Fire(page, control, EventInterface.Event, "invalid", bubbles: false, cancelable: true))
                first ??= control;
            if (!IsLive(page))
                return false;
        }
        if (report && first is not null)
            FocusFromScript(page, first, scroll: true);
        return invalid.Count == 0;
    }

    // Whether a form the user or a script submits may go: every control of it is judged from then on.
    private bool MaySubmit(Load page, HtmlElement form, HtmlElement? submitter)
    {
        if (form.HasAttribute("novalidate") || submitter?.HasAttribute("formnovalidate") == true)
            return true;
        foreach (HtmlElement control in ControlsIn(form))
            if (FieldOf(control) is { IsUserJudged: false } field)
            {
                field.IsUserJudged = true;
                FieldStatesChanged(field);
            }
        return CheckValidity(page, form, report: true);
    }
}

using Darkraise.Css.Cascade;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>
/// The directionality of a form's controls (HTML §3.2.6.4), which a <c>dirname</c> attribute sends. What the text of an
/// element around them says is kept, so that a form with many of them reads it once.
/// </summary>
internal sealed class FormSubmissionDirection
{
    private readonly Dictionary<HtmlElement, bool> _byText = new(ReferenceEqualityComparer.Instance);

    internal bool IsRightToLeft(HtmlElement control, string value)
    {
        DirectionState state = ElementDirection.StateOf(control);
        // What the control holds now may be other than its markup says.
        if (state == DirectionState.Auto)
            return ElementDirection.FirstStrong(value, DomBindings.Meter) == true;
        HtmlElement? decides = control;
        for (; state == DirectionState.None; state = ElementDirection.StateOf(decides))
        {
            Heap.Step();
            decides = decides.ParentElement;
            if (decides is null)
                return false;
        }
        if (state != DirectionState.Auto)
            return state == DirectionState.RightToLeft;
        if (!_byText.TryGetValue(decides, out bool isRightToLeft))
            _byText[decides] = isRightToLeft = ElementDirection.IsRightToLeft(decides, DomBindings.Meter);
        return isRightToLeft;
    }
}

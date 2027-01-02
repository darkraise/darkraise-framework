using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

internal sealed partial class DomBindings
{
    /// <summary>Has the page hear of something that went against a policy, in a task of its own (CSP 3 §5.5).</summary>
    /// <param name="text">What it is told.</param>
    /// <param name="element">The element that it is about, or null.</param>
    internal void QueueViolation(ViolationText text, HtmlElement? element)
    {
        if (!IsRunnable || !HasRoomForTask)
            return;
        QueueCounted(
            () => TellViolation(text, element),
            text.Document,
            text.Referrer,
            text.Blocked,
            text.Policy,
            text.Sample,
            text.Source
        );
    }

    private void TellViolation(ViolationText text, HtmlElement? element) =>
        Fire(
            element is not null && IsInPage(element) ? element : Document,
            EventInterface.SecurityPolicyViolation,
            "securitypolicyviolation",
            bubbles: true,
            cancelable: false,
            ("documentURI", text.Document),
            ("referrer", text.Referrer),
            ("blockedURI", text.Blocked),
            ("violatedDirective", text.Directive),
            ("effectiveDirective", text.Directive),
            ("originalPolicy", text.Policy),
            ("sourceFile", text.Source ?? ""),
            ("sample", text.Sample),
            ("disposition", text.Disposition),
            ("statusCode", text.Status),
            ("lineNumber", text.Line),
            ("columnNumber", text.Column)
        );
}

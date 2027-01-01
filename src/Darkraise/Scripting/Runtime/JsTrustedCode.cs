namespace Darkraise.Scripting.Runtime;

/// <summary>A text that the page vouched for as code (<c>TrustedScript</c>): <c>eval</c> runs it as it runs a string.</summary>
internal sealed class JsTrustedCode(JsObject prototype, string text) : JsObject(prototype)
{
    /// <summary>Gets the code.</summary>
    public string Text => text;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Text);
    }
}

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// A string made by joining two others, kept as its parts until something reads its text: a script that builds a page
/// with <c>html += row</c> copies each row once, not the whole text at every step.
/// </summary>
internal sealed class JsRope : HeapItem
{
    // A shorter join is copied at once.
    public const int MinLength = 256;

    private const int Bytes = 56;

    // Each a string or a rope, never empty; null once the text is made.
    private object? _left;
    private object? _right;
    private string? _text;

    public JsRope(JsValue left, JsValue right, int length)
        : base(Bytes)
    {
        _left = left.Ref;
        _right = right.Ref;
        Length = length;
    }

    public int Length { get; }

    public string Text
    {
        get
        {
            if (_text is not null)
                return _text;
            Heap.StepText(Length);
            Heap.Allocate(Heap.StringBytes(Length));
            _text = string.Create(Length, this, static (text, rope) => rope.CopyTo(text));
            _left = null;
            _right = null;
            return _text;
        }
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes);
        tracer.VisitReference(_text);
        tracer.VisitReference(_left);
        tracer.VisitReference(_right);
    }

    // Fills the text from its end, so a chain of appends keeps one pending part however long it is.
    private void CopyTo(Span<char> text)
    {
        var pending = new Stack<object>();
        pending.Push(_left!);
        pending.Push(_right!);
        int end = text.Length;
        while (pending.TryPop(out object? part))
        {
            if (part is JsRope { _text: null } rope)
            {
                pending.Push(rope._left!);
                pending.Push(rope._right!);
                continue;
            }
            string piece = part as string ?? ((JsRope)part)._text!;
            end -= piece.Length;
            piece.CopyTo(text[end..]);
        }
    }
}

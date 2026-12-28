namespace Darkraise.Web.Command;

// The output, cut after a number of characters; a page decides how long it would be.
internal sealed class BoundedText(TextWriter writer, int most)
{
    private int _left = most;

    internal bool IsCut { get; private set; }

    internal int Left => _left;

    internal void Write(ReadOnlySpan<char> text)
    {
        if (IsCut)
            return;
        if (text.Length > _left)
        {
            text = text[..(_left > 0 && char.IsHighSurrogate(text[_left - 1]) ? _left - 1 : _left)];
            IsCut = true;
        }
        _left -= text.Length;
        writer.Write(text);
    }

    internal void WriteLine(ReadOnlySpan<char> text)
    {
        Write(text);
        Write("\n");
    }
}

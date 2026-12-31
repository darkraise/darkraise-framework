using System.Text;

namespace Darkraise.Documents.Epub;

/// <summary>A range of the source and the text, not escaped, that takes its place.</summary>
internal readonly record struct EpubTextSplice(int Start, int Length, string Text, bool IsInCData);

/// <summary>Copies the source of a document and puts new text into it.</summary>
internal sealed class EpubTextWriter(string source)
{
    private readonly StringBuilder _output = new(source.Length);

    /// <summary>Writes the document. A splice that begins inside the one before it is left out.</summary>
    internal string Write(IEnumerable<EpubTextSplice> splices)
    {
        int position = 0;
        bool isInCData = false;
        foreach (EpubTextSplice splice in splices)
        {
            if (splice.Start < position)
                continue;
            Copy(position, splice.Start, isInCData);
            isInCData = splice.IsInCData;
            foreach (char one in LooseXml.Clean(splice.Text))
                Append(one, isInCData);
            position = splice.Start + splice.Length;
        }

        Copy(position, source.Length, isInCData);
        return _output.ToString();
    }

    private void Copy(int start, int end, bool isInCData)
    {
        // The change before this place can have put "]]" or "]" before what follows, and "]]>" is not allowed in a text.
        int brackets = start < end && source[start] == ']' ? 1 : 0;
        if (start + brackets < end && source[start + brackets] == '>' && EndsWithBrackets(2 - brackets))
        {
            _output.Append(source, start, brackets);
            Append('>', isInCData);
            start += brackets + 1;
        }

        _output.Append(source, start, end - start);
    }

    private void Append(char one, bool isInCData)
    {
        if (!isInCData)
        {
            _ = one switch
            {
                '&' => _output.Append("&amp;"),
                '<' => _output.Append("&lt;"),
                '>' => _output.Append("&gt;"),
                _ => _output.Append(one),
            };
            return;
        }

        if (one == '>' && EndsWithBrackets(2))
            _output.Append("]]><![CDATA[");
        _output.Append(one);
    }

    private bool EndsWithBrackets(int count) => _output.Length >= count && _output[^1] == ']' && _output[^count] == ']';
}

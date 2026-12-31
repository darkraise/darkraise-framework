using System.Text;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>Adds pieces to a paragraph, and joins the texts that look the same: the program cuts them without need.</summary>
internal sealed class WordInlineWriter(IList<WordInline> inlines, OfficePackage package)
{
    private readonly StringBuilder _text = new();
    private WordText? _last;

    internal void Add(WordInline inline)
    {
        if (inline is not WordText text)
        {
            End();
            package.Count();
            inlines.Add(inline);
            return;
        }

        if (text.Text.Length == 0)
            return;
        if (_last is null || !_last.LooksLike(text))
        {
            End();
            package.Count();
            inlines.Add(text);
            _last = text;
        }

        _text.Append(text.Text);
    }

    /// <summary>Gives the last text its letters.</summary>
    internal void End()
    {
        if (_last is not null)
            _last.Text = _text.ToString();
        _last = null;
        _text.Clear();
    }
}

using System.Text;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Inference.Templates;

/// <summary>Neighbouring characters, from <see cref="Start"/> up to and without <see cref="End"/>.</summary>
internal readonly record struct TextRun(int Start, int End);

/// <summary>
/// A text that knows which of its characters came from a message and which the template wrote itself. Only the latter can hold
/// tokens that steer the model.
/// </summary>
internal sealed class MarkedText
{
    internal static readonly MarkedText Empty = new("", []);

    // In order, none empty, and never two that touch.
    private readonly TextRun[] _message;

    internal MarkedText(string text, TextRun[] message)
    {
        Text = text;
        _message = message;
    }

    internal string Text { get; }

    internal bool HasMessageText => _message.Length > 0;

    internal static MarkedText FromTemplate(string text) => From(text, isMessage: false);

    internal static MarkedText FromMessage(string text) => From(text, isMessage: true);

    internal static MarkedText From(string text, bool isMessage) =>
        text.Length == 0 ? Empty : new MarkedText(text, isMessage ? [new TextRun(0, text.Length)] : []);

    /// <summary>Writes the upper case of each character, which is two or three for a few of them.</summary>
    internal MarkedText ToUpper(MarkedTextBuilder upper, TemplateBudget budget)
    {
        // .NET gives one character for each, and leaves the two that would become ASCII.
        string text = Text.ToUpperInvariant().Replace('ı', 'I').Replace('ſ', 'S');
        MarkedText single = new(text, _message);
        int done = 0;
        for (int i = 0; i < Text.Length; i++)
        {
            int special =
                Text[i] < SpecialCasing.UpperCodePoints[0] ? -1 : SpecialCasing.UpperCodePoints.BinarySearch((int)Text[i]);
            if (special < 0)
                continue;
            budget.Spend();
            upper.Append(single, done, i - done).Append(From(SpecialCasing.UpperTexts[special], FindMessage(i, i + 1).Any()));
            done = i + 1;
        }

        return upper.Append(single, done, text.Length - done).Build();
    }

    /// <summary>The characters that the template wrote itself.</summary>
    internal IReadOnlyList<Range> FindTrusted()
    {
        List<Range> trusted = [];
        int done = 0;
        foreach (TextRun run in _message)
        {
            if (run.Start > done)
                trusted.Add(done..run.Start);
            done = run.End;
        }

        if (done < Text.Length)
            trusted.Add(done..Text.Length);
        return trusted;
    }

    /// <summary>The runs of message text among some of the characters, with the places that they have in this text.</summary>
    internal IEnumerable<TextRun> FindMessage(int start, int end)
    {
        int low = 0;
        int high = _message.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_message[middle].End <= start)
                low = middle + 1;
            else
                high = middle;
        }

        for (; low < _message.Length && _message[low].Start < end; low++)
            yield return new TextRun(Math.Max(_message[low].Start, start), Math.Min(_message[low].End, end));
    }
}

/// <summary>Joins texts and keeps what is known about their characters. Every text that a template makes comes from here.</summary>
internal sealed class MarkedTextBuilder(TemplateBudget budget)
{
    internal const int MaxLength = 16 * 1024 * 1024;

    private readonly StringBuilder _text = new();
    private readonly List<TextRun> _message = [];

    internal MarkedTextBuilder Append(string templateText)
    {
        Reserve(templateText.Length);
        _text.Append(templateText);
        return this;
    }

    internal MarkedTextBuilder Append(MarkedText text) => Append(text, 0, text.Text.Length);

    internal MarkedTextBuilder Append(MarkedText text, int start, int length)
    {
        Reserve(length);
        int offset = _text.Length - start;
        _text.Append(text.Text, start, length);
        foreach (TextRun run in text.FindMessage(start, start + length))
        {
            TextRun moved = new(run.Start + offset, run.End + offset);
            if (_message.Count > 0 && _message[^1].End == moved.Start)
                _message[^1] = _message[^1] with { End = moved.End };
            else
            {
                budget.SpendText(TemplateBudget.CharactersOfARun);
                _message.Add(moved);
            }
        }

        return this;
    }

    internal MarkedText Build() => _text.Length == 0 ? MarkedText.Empty : new MarkedText(_text.ToString(), [.. _message]);

    private void Reserve(int length)
    {
        if (length > MaxLength - _text.Length)
            throw new TemplateFailure($"a text of it is longer than {MaxLength} characters");
        budget.SpendText(length);
    }
}

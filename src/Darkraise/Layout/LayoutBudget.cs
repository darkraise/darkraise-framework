using Darkraise.Css.Selectors;

namespace Darkraise.Layout;

/// <summary>
/// What one pass of layout may take. Its steps go to the page's meter, which ends the pass by throwing once its time is up;
/// what it keeps is held to two sizes, and past either the pass goes on: no more boxes and text are laid out, or the rest of
/// each paragraph stays on one line.
/// </summary>
internal sealed class LayoutBudget
{
    private readonly ISelectorMeter? _meter;
    private long _content;
    private long _lines;
    private readonly int _part;

    // Part: how many times less than a whole pass may keep.
    internal LayoutBudget(ISelectorMeter? meter, int part = 1)
    {
        _meter = meter;
        _part = part;
        _content = LayoutLimits.MaxContentBytes / part;
        _lines = LayoutLimits.MaxLineBytes / part;
    }

    // For another layout in place of the one this was for.
    internal LayoutBudget Renewed() => new(_meter, _part);

    // Boxes or text were left out.
    internal bool IsContentCut { get; private set; }

    // Lines were left unbroken.
    internal bool AreLinesCut { get; private set; }

    internal void Step(int count) => _meter?.Step(count);

    // False when what is about to be kept with the boxes no longer fits.
    internal bool TakeContent(long bytes)
    {
        if (IsContentCut || bytes > _content)
        {
            IsContentCut = true;
            return false;
        }
        _content -= bytes;
        return true;
    }

    // The characters of text that still fit.
    internal int TextRoom => (int)Math.Min(int.MaxValue - 1, _content / LayoutLimits.BytesPerCharacter);

    internal bool TakeBox() => TakeContent(LayoutLimits.BytesPerBox);

    // As much of a text box's text as fits, box included; empty when none does.
    internal string TakeText(string text)
    {
        if (!TakeBox())
            return "";
        long fits = _content / LayoutLimits.BytesPerCharacter;
        if (text.Length > fits)
        {
            IsContentCut = true;
            int end = (int)fits;
            if (end > 0 && char.IsHighSurrogate(text[end - 1]))
                end--;
            text = text[..end];
        }
        _content -= (long)text.Length * LayoutLimits.BytesPerCharacter;
        return text;
    }

    // How many more things of a size fit with the lines.
    internal int LineRoom(int bytes) => (int)Math.Clamp(_lines / bytes, 0, int.MaxValue);

    // As if there were no room left for lines.
    internal void CutLines() => AreLinesCut = true;

    // Counts what a box's lines, tracks or fragments keep; negative for those a later layout of the box replaces.
    internal void TakeLines(long bytes)
    {
        _lines -= bytes;
        if (_lines < 0)
            AreLinesCut = true;
    }
}

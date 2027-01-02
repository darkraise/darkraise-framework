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
    private readonly long _room;

    // Part: how many times less than a whole pass may keep. Room: what there is for the boxes, the lines and the display list, which
    // share it as they share the limits.
    internal LayoutBudget(ISelectorMeter? meter, int part = 1, long room = long.MaxValue)
    {
        (_meter, _part, _room) = (meter, part, room);
        _content = MostContent;
        _lines = MostLines;
    }

    // A pass that has this much is cut by the limits alone.
    internal const long WholeRoom = 2 * LayoutLimits.MaxContentBytes;

    private long MostContent => Math.Min(LayoutLimits.MaxContentBytes / _part, _room / 2);

    private long MostLines => Math.Min(LayoutLimits.MaxLineBytes / _part, _room / 4);

    internal static long DisplayBytes(long room) => Math.Min(LayoutLimits.MaxDisplayBytes, room / 4);

    // For another layout in place of the one this was for.
    internal LayoutBudget Renewed() => new(_meter, _part, _room);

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

    // How much was kept so far.
    internal long ContentTaken => MostContent - _content;

    internal long LinesTaken => MostLines - _lines;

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

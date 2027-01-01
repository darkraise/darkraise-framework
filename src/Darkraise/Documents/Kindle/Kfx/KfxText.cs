using System.Xml.Linq;
using Darkraise.Documents.Kindle.Ion;
using static Darkraise.Documents.FictionBook.FictionBookNames;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>A place in a document that is written.</summary>
/// <param name="Element">The element that what comes next goes into.</param>
/// <param name="Language">The language there.</param>
/// <param name="IsRightToLeft">Whether text runs from right to left there.</param>
/// <param name="Depth">In how many elements it is, about.</param>
/// <param name="IsInLine">Whether it is in a line, where no blocks stand.</param>
/// <param name="IsInLink">Whether it is in a link.</param>
/// <param name="IsInRuby">Whether a reading is given for it.</param>
internal readonly record struct KfxSpot(
    XElement Element,
    string? Language,
    bool IsRightToLeft = false,
    int Depth = 0,
    bool IsInLine = false,
    bool IsInLink = false,
    bool IsInRuby = false
);

/// <summary>What is made for a part of a text.</summary>
/// <param name="Outer">The outer element; null when the part needs none, or cannot have it here.</param>
/// <param name="Inner">Where its text goes.</param>
/// <param name="Ruby">The element that its reading goes into.</param>
/// <param name="IsLater">Whether it can have one behind what stands around it.</param>
internal readonly record struct KfxLook(XElement? Outer, KfxSpot Inner = default, XElement? Ruby = null, bool IsLater = false);

/// <summary>
/// The text of an element, in which looks, links and readings are told as places: from which letter on, and for how many. A
/// letter is one of Unicode, whatever its length as UTF-16.
/// </summary>
internal static class KfxText
{
    /// <summary>Stands in a text for an element in it.</summary>
    internal const char Element = '\uFFFC';

    // Books have two or three.
    private const int MaxOpen = 8;

    /// <summary>The number of letters.</summary>
    internal static int LengthOf(string text) => text.Length - text.Count(char.IsLowSurrogate);

    /// <summary>Writes a text into an element.</summary>
    /// <param name="target">The element.</param>
    /// <param name="text">The text.</param>
    /// <param name="events">What is told about parts of it: from which letter on, for how many letters, and what.</param>
    /// <param name="names">The names of places in it that links lead to.</param>
    /// <param name="open">Makes the elements for a part.</param>
    /// <param name="write">Writes a piece of the text with nothing special in it.</param>
    internal static void Write(
        KfxSpot target,
        string text,
        IEnumerable<(long Start, long Length, IonValue Event)> events,
        IReadOnlyList<(int Offset, string Name)> names,
        Func<KfxSpot, IonValue, KfxLook> open,
        Action<KfxSpot, string> write
    )
    {
        Func<int, int> place = PlacesOf(text);
        var parts = new List<Part>();
        var breaks = new SortedSet<int> { 0, text.Length };
        foreach ((long start, long length, IonValue told) in events)
        {
            if (start is < 0 or > int.MaxValue || length is <= 0 or > int.MaxValue)
                continue;
            var part = new Part(place((int)start), place((int)Math.Min(start + length, int.MaxValue)), told);
            if (part.Start == part.End)
                continue;
            parts.Add(part);
            breaks.Add(part.Start);
            breaks.Add(part.End);
        }

        Dictionary<int, string> placed = [];
        foreach ((int offset, string name) in names)
        {
            placed.TryAdd(place(offset), name);
            breaks.Add(place(offset));
        }

        Part[] ordered = [.. parts.OrderBy(part => part.Start).ThenByDescending(part => part.End)];
        var stack = new List<(Part Part, KfxLook Look)>();
        // Parts that find no room yet, for example a link that begins in another one.
        var waiting = new List<Part>();
        int next = 0,
            from = 0;
        foreach (int to in breaks)
        {
            if (to > from)
                write(Top(), text[from..to]);
            from = to;
            Close(to);
            for (; next < ordered.Length && ordered[next].Start == to; next++)
                Open(ordered[next]);
            if (placed.TryGetValue(to, out string? name))
                Top().Element.Add(new XElement(Html + "span", new XAttribute("id", name)));
        }

        KfxSpot Top() => stack.Count > 0 ? stack[^1].Look.Inner : target;

        void Open(Part part)
        {
            // A reading stands over the whole of its text, so parts that end in it are divided and not it.
            int first = part.Event[RubyContent].Kind == IonKind.Text ? stack.FindIndex(one => one.Part.End < part.End) : -1;
            Part[] inside = first < 0 || Top().IsInRuby ? [] : CloseFrom(first);
            KfxLook look = stack.Count < MaxOpen ? open(Top(), part.Event) : new KfxLook(null, IsLater: true);
            if (look.Outer is { } outer)
            {
                Top().Element.Add(outer);
                stack.Add((part, look));
            }
            else if (look.IsLater && waiting.Count < MaxOpen)
            {
                waiting.Add(part);
            }

            foreach (Part one in inside)
                Open(one);
        }

        void Close(int at)
        {
            int first = stack.FindIndex(one => one.Part.End <= at);
            if (first < 0)
                return;
            foreach ((Part part, KfxLook look) in stack.Skip(first))
            {
                // A line that got a block has no readings any more.
                if (part.End <= at && look.Ruby is { Name.LocalName: "ruby" } ruby)
                    ruby.Add(new XElement(Html + "rt", LooseXml.Clean(part.Event[RubyContent].Text ?? "")));
            }

            // Parts that reach over the end of another one go on behind it.
            Part[] rest = [.. CloseFrom(first), .. waiting];
            waiting.Clear();
            foreach (Part part in rest)
            {
                if (part.End > at)
                    Open(part);
            }
        }

        Part[] CloseFrom(int first)
        {
            Part[] closed = [.. stack.Skip(first).Select(one => one.Part)];
            stack.RemoveRange(first, closed.Length);
            return closed;
        }
    }

    // From the number of a letter to its place in the text.
    private static Func<int, int> PlacesOf(string text)
    {
        if (LengthOf(text) == text.Length)
            return letter => Math.Min(letter, text.Length);
        var places = new List<int>(text.Length + 1);
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsLowSurrogate(text[i]))
                places.Add(i);
        }

        return letter => letter < places.Count ? places[letter] : text.Length;
    }

    private sealed record Part(int Start, int End, IonValue Event);
}

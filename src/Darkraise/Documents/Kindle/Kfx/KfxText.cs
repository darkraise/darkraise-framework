using System.Xml.Linq;
using Darkraise.Documents.Kindle.Ion;
using static Darkraise.Documents.FictionBook.FictionBookNames;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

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
    /// <param name="open">Makes the elements for a part: the outer and the inner one; null when it needs none.</param>
    /// <param name="write">Writes a piece of the text with nothing special in it.</param>
    internal static void Write(
        XElement target,
        string text,
        IEnumerable<(long Start, long Length, IonValue Event)> events,
        IReadOnlyList<(int Offset, string Name)> names,
        Func<XElement, IonValue, (XElement Outer, XElement Inner)?> open,
        Action<XElement, string> write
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
        var stack = new List<(Part Part, XElement Outer, XElement Inner)>();
        int next = 0,
            from = 0;
        foreach (int to in breaks)
        {
            XElement current = stack.Count > 0 ? stack[^1].Inner : target;
            if (to > from)
                write(current, text[from..to]);
            from = to;
            Close(to);
            for (; next < ordered.Length && ordered[next].Start == to; next++)
                Open(ordered[next]);
            if (placed.TryGetValue(to, out string? name))
                (stack.Count > 0 ? stack[^1].Inner : target).Add(new XElement(Html + "span", new XAttribute("id", name)));
        }

        void Open(Part part)
        {
            XElement parent = stack.Count > 0 ? stack[^1].Inner : target;
            if (stack.Count == MaxOpen || open(parent, part.Event) is not { } made)
                return;
            parent.Add(made.Outer);
            stack.Add((part, made.Outer, made.Inner));
        }

        void Close(int at)
        {
            int first = stack.FindIndex(one => one.Part.End <= at);
            if (first < 0)
                return;
            // Parts that reach over the end of another one go on behind it.
            Part[] rest = [.. stack.Skip(first).Select(one => one.Part).Where(part => part.End > at)];
            foreach ((Part part, _, XElement inner) in stack.Skip(first))
            {
                if (part.End <= at && part.Event[RubyContent].Text is { } reading)
                    inner.Add(new XElement(Html + "rt", LooseXml.Clean(reading)));
            }

            stack.RemoveRange(first, stack.Count - first);
            foreach (Part part in rest)
                Open(part);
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

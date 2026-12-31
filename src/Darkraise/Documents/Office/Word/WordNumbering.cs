using System.Globalization;
using System.Text;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>The lists of a document. It counts their items in the order of the document.</summary>
internal sealed class WordNumbering
{
    private const int Levels = 9;

    private readonly Dictionary<int, Definition> _definitions = [];
    private readonly Dictionary<int, Instance> _instances = [];
    private int _lastList;

    internal static WordNumbering Read(OfficePackage package, string? path)
    {
        var numbering = new WordNumbering();
        using PartReader? xml = package.OpenXml(path);
        if (xml is null)
            return numbering;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "abstractNum" && xml.GetNumber("abstractNumId") is { } definition)
            {
                package.Count(Levels);
                numbering._definitions.TryAdd(definition, ReadDefinition(xml));
            }
            else if (xml.Name == "num" && xml.GetNumber("numId") is { } instance)
            {
                package.Count(Levels);
                numbering._instances.TryAdd(instance, ReadInstance(xml));
            }
        }

        return numbering;
    }

    private static Definition ReadDefinition(PartReader xml)
    {
        var definition = new Definition();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "lvl" && xml.GetNumber("ilvl") is >= 0 and < Levels and var level)
                definition.Levels[level] = ReadLevel(xml);
            else if (xml.Name == "numStyleLink")
                definition.Style = xml.Get("val");
        }

        return definition;
    }

    private static Instance ReadInstance(PartReader xml)
    {
        var instance = new Instance();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "abstractNumId")
                instance.Definition = xml.GetNumber("val") ?? -1;
            else if (xml.Name == "lvlOverride" && xml.GetNumber("ilvl") is >= 0 and < Levels and var level)
            {
                int inner = xml.Depth;
                while (xml.NextChild(inner))
                {
                    if (xml.Name == "startOverride")
                        instance.Starts[level] = xml.GetNumber("val");
                    else if (xml.Name == "lvl")
                        instance.Levels[level] = ReadLevel(xml);
                }
            }
        }

        return instance;
    }

    private static Level ReadLevel(PartReader xml)
    {
        var level = new Level();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "start":
                    level.Start = xml.GetNumber("val") ?? 0;
                    break;
                case "numFmt":
                    level.Format = xml.Get("val") ?? "decimal";
                    break;
                case "lvlText":
                    level.Text = xml.Get("val") is { Length: <= 255 } text ? text : "";
                    break;
                case "lvlRestart":
                    level.Restart = xml.GetNumber("val");
                    break;
                case "isLgl":
                    level.IsDecimal = xml.GetSwitch("val", true);
                    break;
                case "pStyle":
                    level.Style = xml.Get("val");
                    break;
                case "AlternateContent" when xml.MoveToAlternative():
                    int inner = xml.Depth;
                    while (xml.NextChild(inner))
                    {
                        if (xml.Name == "numFmt")
                            level.Format = xml.Get("val") ?? "decimal";
                    }

                    break;
            }
        }

        return level;
    }

    /// <summary>Counts the next item of a list.</summary>
    /// <param name="list">The list's number in the document.</param>
    /// <param name="level">The level that the paragraph names.</param>
    /// <param name="style">The paragraph's style, which may name the level instead.</param>
    /// <param name="styles">The styles, through which one list may name another.</param>
    /// <returns>The item, or null when there is no such list.</returns>
    internal WordListItem? Next(int list, int? level, string? style, WordStyles styles)
    {
        if (Find(list, styles) is not { } instance || !_definitions.TryGetValue(instance.Definition, out Definition? definition))
            return null;
        int at = level ?? Math.Max(0, style is null ? 0 : Array.FindIndex(definition.Levels, one => one?.Style == style));
        if (at is < 0 or >= Levels)
            return null;

        int?[] counts = definition.Counts;
        int[] ids = definition.Ids;
        if (ids[at] == 0)
            Array.Fill(ids, ++_lastList);
        if (instance.Starts[at] is { } start && instance.IsFresh[at])
        {
            // The items go on in the same definition, but they are another list.
            if (counts[at] is not null)
                Array.Fill(ids, ++_lastList, at, Levels - at);
            counts[at] = start;
        }
        else
            counts[at] = counts[at] is { } count ? count + 1 : LevelOf(at).Start;
        instance.IsFresh[at] = false;
        for (int deeper = at + 1; deeper < Levels; deeper++)
        {
            ids[deeper] = ids[at];
            if (LevelOf(deeper).Restart is not { } restart || restart > at)
                counts[deeper] = null;
        }

        Level look = LevelOf(at);
        bool isOrdered = look.Format is not ("bullet" or "none");
        return new WordListItem(ids[at], at, isOrdered) { Number = counts[at] ?? 1, Label = Label() };

        Level LevelOf(int number) => instance.Levels[number] ?? definition.Levels[number] ?? Level.Default;

        string Label()
        {
            // The letters of the fonts for bullets have no meaning of their own.
            if (look.Format == "bullet")
                return look.Text is [>= '\uF000' and <= '\uF0FF'] ? "•" : look.Text;
            var label = new StringBuilder();
            for (int i = 0; i < look.Text.Length; i++)
            {
                if (look.Text[i] == '%' && i + 1 < look.Text.Length && look.Text[i + 1] is >= '1' and <= '9')
                {
                    int other = look.Text[++i] - '1';
                    label.Append(
                        Write(counts[other] ?? LevelOf(other).Start, look.IsDecimal ? "decimal" : LevelOf(other).Format)
                    );
                }
                else
                    label.Append(look.Text[i]);
            }

            return label.ToString();
        }
    }

    private Instance? Find(int list, WordStyles styles)
    {
        for (int i = 0; i < 4 && _instances.TryGetValue(list, out Instance? instance); i++)
        {
            if (_definitions.GetValueOrDefault(instance.Definition)?.Style is not { } style)
                return instance;
            if (styles.Find(style, one => one.Paragraph.List) is not { } next)
                return null;
            list = next;
        }

        return null;
    }

    /// <summary>Writes a number as a label does.</summary>
    internal static string Write(int number, string format) =>
        format switch
        {
            "none" => "",
            "upperRoman" => Roman(number),
            "lowerRoman" => Roman(number).ToLowerInvariant(),
            "upperLetter" => Letters(number),
            "lowerLetter" => Letters(number).ToLowerInvariant(),
            "decimalZero" => number.ToString("00", CultureInfo.InvariantCulture),
            "ordinal" => number.ToString(CultureInfo.InvariantCulture) + Ending(number),
            _ => number.ToString(CultureInfo.InvariantCulture),
        };

    private static string Ending(int number) =>
        (number / 10 % 10, number % 10) switch
        {
            (not 1, 1) => "st",
            (not 1, 2) => "nd",
            (not 1, 3) => "rd",
            _ => "th",
        };

    // A to Z, then AA to ZZ, AAA to ZZZ and so on.
    private static string Letters(int number) =>
        number is > 0 and <= 780 ? new string((char)('A' + (number - 1) % 26), (number - 1) / 26 + 1) : Plain(number);

    private static string Roman(int number)
    {
        if (number is <= 0 or >= 4000)
            return Plain(number);
        ReadOnlySpan<int> values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] names = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var text = new StringBuilder();
        for (int i = 0; i < values.Length; i++)
        {
            for (; number >= values[i]; number -= values[i])
                text.Append(names[i]);
        }

        return text.ToString();
    }

    private static string Plain(int number) => number.ToString(CultureInfo.InvariantCulture);

    private sealed class Definition
    {
        internal Level?[] Levels { get; } = new Level?[WordNumbering.Levels];

        internal int?[] Counts { get; } = new int?[WordNumbering.Levels];

        /// <summary>The lists that the levels count for.</summary>
        internal int[] Ids { get; } = new int[WordNumbering.Levels];

        internal string? Style { get; set; }
    }

    private sealed class Instance
    {
        internal int Definition { get; set; } = -1;

        internal Level?[] Levels { get; } = new Level?[WordNumbering.Levels];

        internal int?[] Starts { get; } = new int?[WordNumbering.Levels];

        internal bool[] IsFresh { get; } = [true, true, true, true, true, true, true, true, true];
    }

    private sealed class Level
    {
        internal static Level Default { get; } = new();

        internal int Start { get; set; } = 1;

        internal string Format { get; set; } = "decimal";

        internal string Text { get; set; } = "";

        internal int? Restart { get; set; }

        internal bool IsDecimal { get; set; }

        internal string? Style { get; set; }
    }
}

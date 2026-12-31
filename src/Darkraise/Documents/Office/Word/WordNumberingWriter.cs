using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>Collects the lists of a new document, and writes how they look.</summary>
internal sealed class WordNumberingWriter
{
    private const int Levels = 9;

    private static readonly string[] s_formats = ["decimal", "lowerLetter", "lowerRoman"];
    private static readonly string[] s_bullets = ["•", "◦", "▪"];

    private readonly Dictionary<int, WordListItem?[]> _lists = [];
    private readonly List<WordListItem?[]> _order = [];
    private readonly Dictionary<int, int> _numbers = [];

    internal bool IsEmpty => _order.Count == 0;

    /// <summary>The number of an item's list. The first item of a level says how the level looks.</summary>
    internal int NumberOf(WordListItem item)
    {
        if (!_lists.TryGetValue(item.ListId, out WordListItem?[]? levels))
        {
            _lists[item.ListId] = levels = new WordListItem?[Levels];
            _order.Add(levels);
            _numbers[item.ListId] = _order.Count;
        }

        levels[Math.Clamp(item.Level, 0, Levels - 1)] ??= item;
        return _numbers[item.ListId];
    }

    internal void Write(PartWriter xml)
    {
        for (int i = 0; i < _order.Count; i++)
        {
            xml.Start("abstractNum").Set("w:abstractNumId", i).Value("multiLevelType", "multilevel");
            WordListItem usual = _order[i].First(item => item is not null)!;
            for (int level = 0; level < Levels; level++)
            {
                WordListItem item = _order[i][level] ?? usual with { Number = 1 };
                xml.Start("lvl").Set("w:ilvl", level);
                xml.Value("start", Math.Max(item.Number, 0));
                xml.Value("numFmt", item.IsOrdered ? s_formats[level % s_formats.Length] : "bullet");
                xml.Value("lvlText", item.IsOrdered ? $"%{level + 1}." : s_bullets[level % s_bullets.Length]);
                xml.Value("lvlJc", "left");
                xml.Start("pPr").Start("ind").Set("w:left", 720 * (level + 1)).Set("w:hanging", 360).End().End();
                xml.End();
            }

            xml.End();
        }

        for (int i = 0; i < _order.Count; i++)
            xml.Start("num").Set("w:numId", i + 1).Value("abstractNumId", i).End();
    }
}

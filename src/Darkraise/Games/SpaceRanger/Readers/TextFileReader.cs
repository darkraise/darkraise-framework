using Darkraise.Extensions;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Readers;

/// <summary>
/// Parses text-format Space Rangers data files.
/// </summary>
public class TextFileReader
{
    private static readonly string[] Separator = ["\r\n", "\r", "\n"];

    public DatFile FromText(string text, SupportedFormats format, bool isRobots = false)
    {
        var wrapped = " ^{\n" + text + "\n}\n";
        var allLines = wrapped.Split(Separator, StringSplitOptions.None);
        var buffer = new LinesBuffer(allLines);
        var root = FromBuffer(buffer, isRobots: isRobots);
        return new DatFile(root, format);
    }

    private DatItem FromBuffer(LinesBuffer buffer, int level = -1, DatItem? parent = null, bool isRobots = false)
    {
        var line = buffer.Get();
        line = line?.LeftOf("//", false)?.Trim() ?? "";

        if (line.Contains('='))
        {
            var (name, _, value) = line.Partition("=");
            return new DatItem
            {
                Type = DatItemType.Pair,
                Name = name,
                Value = value,
                Level = level,
                Parent = parent,
                Path = string.IsNullOrEmpty(parent?.Path) ? name : $"{parent.Path}.{name}",
            };
        }

        if (line.Contains('{'))
        {
            var name = line.TrimEnd('{', '~', '^').Trim();
            var item = new DatItem
            {
                Type = DatItemType.Block,
                Name = name,
                Level = level,
                Parent = parent,
                Path = string.IsNullOrEmpty(parent?.Path) ? name : $"{parent.Path}.{name}",
            };

            if (line.Contains('~'))
                item.Sorted = false;
            else if (line.Contains('^'))
                item.Sorted = true;
            else
            {
                item.Sorted = true;
                item.IsRobots = isRobots;
            }

            while (true)
            {
                var blockLine = buffer.Get();
                if (blockLine is null)
                    break;
                if (blockLine.LeftOf("//", false)?.Trim() == "}")
                    break;

                buffer.Seek(-1);
                var child = FromBuffer(buffer, level + 1, item, isRobots);
                if (child.Type != DatItemType.Empty)
                    item.Children.Add(child);
            }

            return item;
        }

        return new DatItem { Type = DatItemType.Empty };
    }
}

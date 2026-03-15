using System.Text;
using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Games.SpaceRanger.Models;

/// <summary>
/// Represents a single item in a Space Rangers DAT file structure.
/// </summary>
public class DatItem
{
    public int Level { get; set; }
    public DatItemType Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public List<DatItem> Children { get; set; } = [];
    public bool Sorted { get; set; }
    public DatItem? Parent { get; set; }
    public string Path { get; set; } = string.Empty;
    public bool IsRobots { get; set; }

    public override string ToString()
    {
        var builder = new StringBuilder();

        if (Type == DatItemType.Pair)
        {
            builder.Append(' ', Level * 4);
            builder.Append(Name).Append('=').Append(Value);
            return builder.ToString();
        }

        if (Level > -1)
        {
            builder.Append(' ', Level * 4);
            builder.Append(Name).Append(' ');
            if (!IsRobots)
            {
                builder.Append(Sorted ? '^' : '~');
            }
            builder.Append('{').AppendLine();
        }

        foreach (var child in Children)
        {
            builder.Append(child);
            builder.AppendLine();
        }

        if (Level > -1)
        {
            builder.Append(' ', Level * 4);
            builder.Append('}');
        }

        return builder.ToString();
    }
}

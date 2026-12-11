using System.Globalization;
using System.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Assets;

/// <summary>How a Unity texture is cut into sprites.</summary>
public enum UnitySpriteMode
{
    /// <summary>The whole texture is one sprite (Unity's Single and Polygon modes).</summary>
    Single = 1,

    /// <summary>The texture holds the sprites its <c>.meta</c> lists.</summary>
    Multiple = 2,
}

/// <summary>A sprite's nine-slice border: the pixels kept unstretched on each side, measured inward from its edges.</summary>
public readonly record struct SpriteBorder(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Whether every side is zero.</summary>
    public bool IsEmpty => Left == 0 && Top == 0 && Right == 0 && Bottom == 0;
}

/// <summary>One sprite of a Unity texture.</summary>
/// <param name="Name">The sprite's name in Unity.</param>
/// <param name="Bounds">Its rectangle in the texture's pixels, measured from the top-left corner.</param>
/// <param name="Pivot">Its pivot as a fraction of <paramref name="Bounds"/>, (0, 0) the top-left corner.</param>
/// <param name="Border">Its nine-slice border in pixels.</param>
public sealed record UnitySprite(string Name, RectI Bounds, PointD Pivot, SpriteBorder Border);

/// <summary>The sprites a Unity texture's <c>.meta</c> declares.</summary>
public sealed record UnitySpriteSheet(UnitySpriteMode Mode, IReadOnlyList<UnitySprite> Sprites)
{
    /// <summary>The sprites left out because their rectangle lies wholly outside the texture.</summary>
    public int DroppedCount { get; init; }

    /// <summary>Why the <c>.meta</c> could not be read; null when it was. An unreadable sheet lists no sprites.</summary>
    public string? Error { get; init; }
}

/// <summary>Reads the sprites of a texture in a Unity project from the <c>.meta</c> file beside it.</summary>
public static class UnitySprites
{
    private const int SpriteTextureType = 8;
    private const int CustomAlignment = 9;
    private const long MaxMetaLength = 16 * 1024 * 1024;

    /// <summary>
    /// The sprites of the texture at <paramref name="texturePath"/>, whose size is <paramref name="width"/> by
    /// <paramref name="height"/>; null when it has no <c>.meta</c> or its importer does not make it a sprite.
    /// </summary>
    public static UnitySpriteSheet? Read(string texturePath, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(texturePath);
        string metaPath = texturePath + UnityMeta.Extension;
        string text;
        try
        {
            var info = new FileInfo(metaPath);
            if (!info.Exists)
                return null;
            if (info.Length > MaxMetaLength)
                return Unreadable(UnitySpriteMode.Multiple, "The .meta file is too large to read.");
            text = File.ReadAllText(metaPath, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Unreadable(UnitySpriteMode.Multiple, "The .meta file could not be read.");
        }

        return Parse(text, Path.GetFileNameWithoutExtension(texturePath), width, height);
    }

    internal static UnitySpriteSheet? Parse(string text, string textureName, int width, int height)
    {
        List<Line> lines = Lines(text);
        int importer = lines.FindIndex(line => line.Indent == 0 && line.Key == "TextureImporter");
        if (importer < 0)
            return null;

        int? spriteMode = null;
        int? textureType = null;
        string? alignment = null;
        string? pivot = null;
        string? border = null;
        int sheet = -1;
        int end = importer + 1;
        for (; end < lines.Count && lines[end].Indent > 0; end++)
        {
            Line line = lines[end];
            if (line.Indent != 2 || line.IsItem)
                continue;
            switch (line.Key)
            {
                case "spriteMode":
                    spriteMode = Integer(line.Value);
                    break;
                case "textureType":
                    textureType = Integer(line.Value);
                    break;
                case "alignment":
                    alignment = line.Value;
                    break;
                case "spritePivot":
                    pivot = line.Value;
                    break;
                case "spriteBorder":
                    border = line.Value;
                    break;
                case "spriteSheet":
                    sheet = end;
                    break;
            }
        }

        if (textureType != SpriteTextureType || spriteMode is not (1 or 2 or 3))
            return null;

        if (spriteMode != 2)
        {
            if (!TryPivot(alignment, pivot, out PointD singlePivot) || !TryBorder(border, out SpriteBorder singleBorder))
                return Unreadable(UnitySpriteMode.Single, "The sprite's pivot or border could not be read.");
            return new UnitySpriteSheet(
                UnitySpriteMode.Single,
                [new UnitySprite(textureName, new RectI(0, 0, width, height), singlePivot, singleBorder)]
            );
        }

        return sheet < 0 ? new UnitySpriteSheet(UnitySpriteMode.Multiple, []) : ReadSheet(lines, sheet + 1, end, width, height);
    }

    private static UnitySpriteSheet ReadSheet(List<Line> lines, int start, int end, int width, int height)
    {
        int list = -1;
        for (int i = start; i < end && lines[i].Indent > 2; i++)
        {
            if (lines[i].Indent == 4 && !lines[i].IsItem && lines[i].Key == "sprites")
            {
                list = i;
                break;
            }
        }

        if (list < 0)
            return new UnitySpriteSheet(UnitySpriteMode.Multiple, []);

        var sprites = new List<UnitySprite>();
        int dropped = 0;
        int index = list + 1;
        while (index < end && lines[index].Indent == 4 && lines[index].IsItem)
        {
            int itemEnd = index + 1;
            while (itemEnd < end && lines[itemEnd].Indent > 4)
                itemEnd++;
            if (!TryReadSprite(lines, index, itemEnd, out UnitySprite? sprite, out RectI unityRect))
                return Unreadable(UnitySpriteMode.Multiple, $"Sprite {sprites.Count + dropped + 1} could not be read.");

            var flipped = new RectI(unityRect.X, height - unityRect.Bottom, unityRect.Width, unityRect.Height);
            RectI clipped = RectI.Intersect(flipped, new RectI(0, 0, width, height));
            if (clipped.IsEmpty)
                dropped++;
            else
                sprites.Add(sprite! with { Bounds = clipped });
            index = itemEnd;
        }

        return new UnitySpriteSheet(UnitySpriteMode.Multiple, sprites) { DroppedCount = dropped };
    }

    private static bool TryReadSprite(List<Line> lines, int start, int end, out UnitySprite? sprite, out RectI rect)
    {
        sprite = null;
        rect = default;
        string? name = null;
        string? alignment = null;
        string? pivot = null;
        string? border = null;
        double? x = null,
            y = null,
            w = null,
            h = null;
        for (int i = start; i < end; i++)
        {
            Line line = lines[i];
            if (line.Indent == 6 && !line.IsItem)
            {
                switch (line.Key)
                {
                    case "name":
                        name = Scalar(line.Value);
                        break;
                    case "alignment":
                        alignment = line.Value;
                        break;
                    case "pivot":
                        pivot = line.Value;
                        break;
                    case "border":
                        border = line.Value;
                        break;
                    case "rect":
                        for (int j = i + 1; j < end && lines[j].Indent > 6; j++)
                        {
                            Line field = lines[j];
                            if (field.Indent != 8 || field.IsItem)
                                continue;
                            switch (field.Key)
                            {
                                case "x":
                                    x = Number(field.Value);
                                    break;
                                case "y":
                                    y = Number(field.Value);
                                    break;
                                case "width":
                                    w = Number(field.Value);
                                    break;
                                case "height":
                                    h = Number(field.Value);
                                    break;
                            }
                        }

                        break;
                }
            }
        }

        if (name is null || x is null || y is null || w is null || h is null)
            return false;
        if (
            !TryPivot(alignment, pivot, out PointD spritePivot)
            || !TryBorder(border ?? "{x: 0, y: 0, z: 0, w: 0}", out SpriteBorder spriteBorder)
        )
            return false;

        int left = (int)Math.Round(x.Value);
        int bottom = (int)Math.Round(y.Value);
        rect = new RectI(left, bottom, (int)Math.Round(x.Value + w.Value) - left, (int)Math.Round(y.Value + h.Value) - bottom);
        sprite = new UnitySprite(name, rect, spritePivot, spriteBorder);
        return true;
    }

    // Unity's SpriteAlignment, its y measured upward: Center, TopLeft, TopCenter, TopRight, LeftCenter, RightCenter,
    // BottomLeft, BottomCenter, BottomRight, then Custom.
    private static readonly (double X, double Y)[] Presets =
    [
        (0.5, 0.5),
        (0, 1),
        (0.5, 1),
        (1, 1),
        (0, 0.5),
        (1, 0.5),
        (0, 0),
        (0.5, 0),
        (1, 0),
    ];

    private static bool TryPivot(string? alignmentText, string? pivotText, out PointD pivot)
    {
        pivot = default;
        int alignment = alignmentText is null ? 0 : Integer(alignmentText) ?? -1;
        (double X, double Y) unity;
        if (alignment >= 0 && alignment < Presets.Length)
            unity = Presets[alignment];
        else if (
            alignment == CustomAlignment
            && pivotText is not null
            && Map(pivotText) is { } map
            && map.TryGetValue("x", out double px)
            && map.TryGetValue("y", out double py)
        )
            unity = (px, py);
        else
            return false;

        pivot = new PointD(unity.X, 1 - unity.Y);
        return true;
    }

    private static bool TryBorder(string? text, out SpriteBorder border)
    {
        border = default;
        if (text is null)
            return false;
        if (
            Map(text) is not { } map
            || !map.TryGetValue("x", out double left)
            || !map.TryGetValue("y", out double bottom)
            || !map.TryGetValue("z", out double right)
            || !map.TryGetValue("w", out double top)
        )
            return false;

        border = new SpriteBorder(left, top, right, bottom);
        return true;
    }

    private static Dictionary<string, double>? Map(string text)
    {
        ReadOnlySpan<char> body = text.AsSpan().Trim();
        if (body.Length < 2 || body[0] != '{' || body[^1] != '}')
            return null;

        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (Range part in body[1..^1].Split(','))
        {
            ReadOnlySpan<char> pair = body[1..^1][part];
            int colon = pair.IndexOf(':');
            if (colon < 0 || Number(pair[(colon + 1)..].ToString()) is not { } value)
                return null;
            map[pair[..colon].Trim().ToString()] = value;
        }

        return map;
    }

    private static int? Integer(string text) =>
        int.TryParse(text.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
            ? value
            : null;

    private static double? Number(string text) =>
        double.TryParse(text.AsSpan().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
        && double.IsFinite(value)
            ? value
            : null;

    // A plain, single-quoted ('' for a quote) or double-quoted (backslash escapes) YAML scalar on one line.
    private static string Scalar(string text)
    {
        string value = text.Trim();
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
            return value;

        var builder = new StringBuilder(value.Length);
        for (int i = 1; i < value.Length - 1; i++)
        {
            char c = value[i];
            if (c != '\\' || i + 1 >= value.Length - 1)
            {
                builder.Append(c);
                continue;
            }

            char escape = value[++i];
            switch (escape)
            {
                case 'n':
                    builder.Append('\n');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case '0':
                    builder.Append('\0');
                    break;
                case 'x' or 'u' or 'U':
                    int digits =
                        escape == 'x' ? 2
                        : escape == 'u' ? 4
                        : 8;
                    if (
                        i + digits <= value.Length - 2
                        && int.TryParse(
                            value.AsSpan(i + 1, digits),
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture,
                            out int code
                        )
                        && code <= 0x10FFFF
                    )
                    {
                        builder.Append(char.ConvertFromUtf32(code));
                        i += digits;
                    }
                    else
                    {
                        builder.Append('\\').Append(escape);
                    }

                    break;
                default:
                    builder.Append(escape);
                    break;
            }
        }

        return builder.ToString();
    }

    private static UnitySpriteSheet Unreadable(UnitySpriteMode mode, string error) => new(mode, []) { Error = error };

    // A "key: value" line; a list item's "- " counts as indentation, so its first key sits at the item's inner indent.
    private readonly record struct Line(int Indent, bool IsItem, string Key, string Value);

    private static List<Line> Lines(string text)
    {
        var lines = new List<Line>();
        foreach (Range range in text.AsSpan().Split('\n'))
        {
            ReadOnlySpan<char> raw = text.AsSpan()[range].TrimEnd('\r');
            int indent = 0;
            while (indent < raw.Length && raw[indent] == ' ')
                indent++;
            if (indent == raw.Length)
                continue;

            ReadOnlySpan<char> rest = raw[indent..];
            bool item = false;
            if (rest.StartsWith("- ") || rest.SequenceEqual("-".AsSpan()))
            {
                item = true;
                rest = rest.Length > 2 ? rest[2..] : [];
            }

            int colon = rest.IndexOf(": ");
            string key;
            string value;
            if (colon >= 0 && !rest.StartsWith("{") && !rest.StartsWith("- "))
            {
                key = rest[..colon].ToString();
                value = rest[(colon + 2)..].ToString();
            }
            else if (rest.EndsWith(":") && !rest.StartsWith("{"))
            {
                key = rest[..^1].ToString();
                value = "";
            }
            else
            {
                key = "";
                value = rest.ToString();
            }

            lines.Add(new Line(indent, item, key, value));
            if (item && key.Length > 0)
            {
                // The item's first key belongs to the item's body: record the marker, then the key two columns in.
                lines[^1] = new Line(indent, true, "", "");
                lines.Add(new Line(indent + 2, false, key, value));
            }
        }

        return lines;
    }
}

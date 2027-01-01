using System.Text.RegularExpressions;
using Darkraise.Layout;

namespace Darkraise.Tests.Layout.Flow;

/// <summary>
/// Lays a page out from left to right, and again from right to left with left and right exchanged in its styles: every box has
/// to lie at the mirrored place with the same size. A box in a line has its size and what it holds compared, not its place,
/// since words do not turn round.
/// </summary>
internal static partial class MirroredPage
{
    // Sides of the user agent's sheet that do not turn round; the page's own styles still go over them.
    private const string Physical =
        "<style>:where(input[type=checkbox]) { margin: 3px 3px 3px 4px }"
        + ":where(input[type=radio]) { margin: 3px 3px 0 5px }</style>";

    internal static List<string> Differences(string html, float width = 1280, float height = 800, string? directory = null)
    {
        LayoutBox page = WebUnitLayout.Load(Physical + html, width, height, directory).Layout.Root!;
        LayoutBox mirrored = WebUnitLayout.Load(MirrorOf(Physical + html), width, height, directory).Layout.Root!;
        var comparison = new Comparison(width);
        comparison.Compare(page, mirrored, default, default, "");
        return comparison.Differences;
    }

    private readonly record struct Offset(float X, float Y);

    private sealed class Comparison(float width)
    {
        internal List<string> Differences { get; } = [];

        // At and otherAt: where the boxes' coordinates start.
        internal void Compare(LayoutBox box, LayoutBox other, Offset at, Offset otherAt, string path, float wider = 0)
        {
            at = new Offset(at.X + box.X, at.Y + box.Y);
            otherAt = new Offset(otherAt.X + other.X, otherAt.Y + other.Y);
            path += "/" + NameOf(box);
            // The fragments of an inline box are its lines' part; what is in it has its place from their container.
            if (box.Kind != BoxKind.Inline)
            {
                var expected = new LayoutRect(width - at.X - box.Width, at.Y, box.Width, box.Height);
                var actual = new LayoutRect(otherAt.X, otherAt.Y, other.Width - wider, other.Height);
                if (!IsNear(expected, actual))
                    Differences.Add($"{path}: {Show(actual)}, not {Show(expected)}");
            }
            // The margin at the end takes what sticks out of the container only where the box is placed by it.
            bool endIsFree = box.Style.Margin(3, 0) is null && other.Margin.Left < 0;
            if (box.Margin.Left != other.Margin.Right || box.Margin.Right != other.Margin.Left && !endIsFree)
                Differences.Add($"{path}: margins {other.Margin}, not the mirror of {box.Margin}");
            if (MirrorOf(box.Border) != other.Border || MirrorOf(box.Padding) != other.Padding)
                Differences.Add($"{path}: borders {other.Border} and padding {other.Padding}, not the mirror");
            if (box.Table is { } grid && !LinesOf(grid, box.Width).SequenceEqual(other.Table!.ColumnLines))
                Differences.Add($"{path}: column lines {string.Join(' ', other.Table!.ColumnLines)}, not the mirror");
            if (box.Children.Count != other.Children.Count)
            {
                Differences.Add($"{path}: {other.Children.Count} children, not {box.Children.Count}");
                return;
            }
            if (box.Marker is { } marker)
                Compare(marker, other.Marker!, at, otherAt, path + "::marker", WiderIn(other.Marker!));
            for (int i = 0; i < box.Children.Count; i++)
            {
                LayoutBox child = box.Children[i];
                if (child.Kind is BoxKind.Text or BoxKind.LineBreak)
                    continue;
                Compare(child, other.Children[i], at, otherAt, path + $"[{i}]");
            }
        }
    }

    private static BoxEdges MirrorOf(BoxEdges edges) => new(edges.Top, edges.Left, edges.Bottom, edges.Right);

    private static IEnumerable<float> LinesOf(TableGrid grid, float width) => grid.ColumnLines.Select(x => width - x);

    private static bool IsNear(LayoutRect a, LayoutRect b) =>
        (a.Width, a.Height) == (b.Width, b.Height) && MathF.Abs(a.X - b.X) < 0.002f && MathF.Abs(a.Y - b.Y) < 0.002f;

    private static string NameOf(LayoutBox box) =>
        box.Element is not { } element ? box.Kind.ToString()
        : element.Id is { Length: > 0 } id ? $"{element.LocalName}#{id}"
        : element.LocalName;

    // The space that ends a number has the level of the marker itself, so the number and it are two parts of the text, which
    // are each 1/64 px wider.
    private static float WiderIn(LayoutBox marker) =>
        marker.Children is [{ Text: [.., ' '] }] && marker.Flow.IsRightToLeft ? 2 / 64f : 0;

    private static string Show(LayoutRect rect) => FormattableString.Invariant($"{rect.X},{rect.Y} {rect.Width}x{rect.Height}");

    internal static string MirrorOf(string html)
    {
        html = Sheets().Replace(html, sheet => Turned(sheet.Value));
        html = StyleAttributes().Replace(html, style => Turned(style.Value));
        html = Alignments().Replace(html, side => side.Groups[1].Value + Other(side.Groups[2].Value));
        // Numbers and signs run on with the words, so that a text has as many pieces as from left to right.
        return "<style>html { direction: rtl } *, ::before, ::after, ::marker { unicode-bidi: bidi-override }</style>" + html;
    }

    private static string Turned(string css) =>
        Declarations()
            .Replace(
                css,
                declaration =>
                {
                    string name = declaration.Groups[1].Value;
                    string value = declaration.Groups[2].Value;
                    if (IsOfFourSides(name) && Values().Matches(value) is { Count: 4 } sides)
                        value = $"{sides[0].Value} {sides[3].Value} {sides[2].Value} {sides[1].Value}{ImportantOf(value)}";
                    if (name is "float" or "clear" or "text-align" || name.StartsWith("justify-", StringComparison.Ordinal))
                        value = Sides().Replace(value, side => Other(side.Value));
                    name = name.Replace("-inline-start", "-left", StringComparison.Ordinal)
                        .Replace("-inline-end", "-right", StringComparison.Ordinal);
                    return Sides().Replace(name, side => Other(side.Value)) + ":" + value;
                }
            );

    private static bool IsOfFourSides(string name) =>
        name is "margin" or "padding" or "inset" or "border-width" or "border-style" or "border-color";

    private static string ImportantOf(string value) =>
        value.Contains("!important", StringComparison.Ordinal) ? " !important" : "";

    private static string Other(string side) => side == "left" ? "right" : "left";

    [GeneratedRegex("<style.*?</style>", RegexOptions.Singleline)]
    private static partial Regex Sheets();

    [GeneratedRegex("""(?<=\s)style\s*=\s*("[^"]*"|'[^']*'|[^\s>"']+)""")]
    private static partial Regex StyleAttributes();

    [GeneratedRegex("""(\salign=["']?)(left|right)""")]
    private static partial Regex Alignments();

    // A name after the start of a block, a declaration or the attribute, and its value.
    [GeneratedRegex("""(?<=[{;"'\s=/])([a-z-]+)\s*:([^;{}"']*)(?=[;}"']|$)""")]
    private static partial Regex Declarations();

    [GeneratedRegex(@"[^\s(!]+(\([^()]*(\([^()]*\)[^()]*)*\))?(?<!important)")]
    private static partial Regex Values();

    [GeneratedRegex(@"\b(left|right)\b")]
    private static partial Regex Sides();
}

using System.Globalization;
using System.Text;

namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>
/// Element paths: <c>/</c>-separated segments from a window's client root, each the element's canonical role name, then
/// <c> "name"</c> when the name is not empty (<c>"</c> and <c>\</c> escaped with <c>\</c>), then <c>#n</c> when the
/// element is the n-th (n &gt; 1) of its parent's children with that role and name.
/// </summary>
internal static class ElementPath
{
    internal readonly record struct Segment(ElementRole Role, string Name, int Occurrence);

    /// <summary>
    /// <paramref name="parentPath"/> with one more segment, or null when the parent has no path or
    /// <paramref name="role"/> has no canonical name. The empty parent path is the client root.
    /// <paramref name="occurrence"/> counts from 1 among the parent's children with the same role and name.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="occurrence"/> is less than 1.</exception>
    internal static string? Append(string? parentPath, ElementRole role, string name, int occurrence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(occurrence, 1);
        if (parentPath is null)
            return null;
        var roleName = ElementRoleNames.Name(role);
        if (roleName is null)
            return null;

        var builder = new StringBuilder(parentPath);
        if (parentPath.Length > 0)
            builder.Append('/');
        builder.Append(roleName);
        if (name.Length > 0)
        {
            builder.Append(" \"");
            foreach (var c in name)
            {
                if (c is '"' or '\\')
                    builder.Append('\\');
                builder.Append(c);
            }
            builder.Append('"');
        }
        if (occurrence > 1)
            builder.Append('#').Append(occurrence.ToString(CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    /// <summary>The segments of <paramref name="path"/>, none for the empty path, or null when it does not parse.</summary>
    internal static List<Segment>? Parse(string path)
    {
        var segments = new List<Segment>();
        if (path.Length == 0)
            return segments;
        var i = 0;
        while (true)
        {
            if (!TryParseSegment(path, ref i, out var segment))
                return null;
            segments.Add(segment);
            if (i == path.Length)
                return segments;
            if (path[i] != '/')
                return null;
            i++;
        }
    }

    static bool TryParseSegment(string path, ref int i, out Segment segment)
    {
        segment = default;
        var start = i;
        while (i < path.Length && path[i] != '/' && path[i] != '#' && !StartsName(path, i))
            i++;
        if (!ElementRoleNames.TryParse(path[start..i], out var role))
            return false;

        var name = "";
        if (StartsName(path, i))
        {
            i += 2;
            var builder = new StringBuilder();
            while (true)
            {
                if (i >= path.Length)
                    return false;
                var c = path[i++];
                if (c == '"')
                    break;
                if (c == '\\')
                {
                    if (i >= path.Length || path[i] is not ('"' or '\\'))
                        return false;
                    c = path[i++];
                }
                builder.Append(c);
            }
            if (builder.Length == 0)
                return false;
            name = builder.ToString();
        }

        var occurrence = 1;
        if (i < path.Length && path[i] == '#')
        {
            var digits = ++i;
            while (i < path.Length && char.IsAsciiDigit(path[i]))
                i++;
            // Append never writes a leading zero, so one is refused, and #0 with it.
            if (
                i == digits
                || path[digits] == '0'
                || !int.TryParse(path.AsSpan(digits, i - digits), NumberStyles.None, CultureInfo.InvariantCulture, out occurrence)
            )
                return false;
        }

        segment = new Segment(role, name, occurrence);
        return true;
    }

    static bool StartsName(string path, int i) => i + 1 < path.Length && path[i] == ' ' && path[i + 1] == '"';
}

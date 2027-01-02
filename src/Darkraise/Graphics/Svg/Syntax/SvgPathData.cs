// Origin: https://github.com/linebender/svgtypes/blob/v0.15.3/src/path.rs
// Version: svgtypes 0.15.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Syntax;

/// <summary>Reads path data, as in the <c>d</c> attribute. What comes after the first mistake is left out, as SVG asks.</summary>
internal static class SvgPathData
{
    internal static GraphicsPath Parse(string text, SvgWork work)
    {
        var reader = new SvgReader(text);
        var path = new PathBuilder();
        PointD at = default,
            start = default;
        // The last control point, for the smooth curves that go on from it.
        PointD control = default;
        char before = '\0',
            drawn = '\0';
        Span<double> n = stackalloc double[6];
        int counted = 0;
        while (!reader.IsDone())
        {
            char command = reader.Current;
            if ("MmZzLlHhVvCcSsQqTtAa".Contains(command))
            {
                if (before == '\0' && command is not ('M' or 'm'))
                    break;
                reader.Position++;
            }
            else if (before is '\0' or 'Z' or 'z' || !(char.IsAsciiDigit(command) || command is '.' or '-' or '+'))
            {
                break;
            }
            else
            {
                command = before switch
                {
                    'M' => 'L',
                    'm' => 'l',
                    _ => before,
                };
            }

            char kind = char.ToLowerInvariant(command);
            bool largeArc = false,
                sweep = false;
            int count = kind switch
            {
                'm' or 'l' or 't' => 2,
                'h' or 'v' => 1,
                'c' => 6,
                's' or 'q' => 4,
                'a' => 5,
                _ => 0,
            };
            int read = 0;
            for (; read < count; read++)
            {
                if (kind == 'a' && read == 3 && !(TryReadFlag(ref reader, out largeArc) && TryReadFlag(ref reader, out sweep)))
                    break;
                if (!reader.TryReadListNumber(out n[read]))
                    break;
            }

            if (read < count)
                break;
            PointD from = char.IsAsciiLetterLower(command) ? at : default;
            switch (kind)
            {
                case 'm':
                    at = start = new PointD(from.X + n[0], from.Y + n[1]);
                    path.MoveTo(at.X, at.Y);
                    break;
                case 'z':
                    path.Close();
                    at = start;
                    break;
                case 'l':
                    at = new PointD(from.X + n[0], from.Y + n[1]);
                    path.LineTo(at.X, at.Y);
                    break;
                case 'h':
                    at = at with { X = from.X + n[0] };
                    path.LineTo(at.X, at.Y);
                    break;
                case 'v':
                    at = at with { Y = from.Y + n[0] };
                    path.LineTo(at.X, at.Y);
                    break;
                case 'c':
                    control = new PointD(from.X + n[2], from.Y + n[3]);
                    at = new PointD(from.X + n[4], from.Y + n[5]);
                    path.CubicTo(from.X + n[0], from.Y + n[1], control.X, control.Y, at.X, at.Y);
                    break;
                case 's':
                    PointD first = drawn is 'c' or 's' ? Mirror(control, at) : at;
                    control = new PointD(from.X + n[0], from.Y + n[1]);
                    at = new PointD(from.X + n[2], from.Y + n[3]);
                    path.CubicTo(first.X, first.Y, control.X, control.Y, at.X, at.Y);
                    break;
                case 'q':
                    control = new PointD(from.X + n[0], from.Y + n[1]);
                    at = new PointD(from.X + n[2], from.Y + n[3]);
                    path.QuadraticTo(control.X, control.Y, at.X, at.Y);
                    break;
                case 't':
                    control = drawn is 'q' or 't' ? Mirror(control, at) : at;
                    at = new PointD(from.X + n[0], from.Y + n[1]);
                    path.QuadraticTo(control.X, control.Y, at.X, at.Y);
                    break;
                case 'a':
                    at = new PointD(from.X + n[3], from.Y + n[4]);
                    path.ArcTo(n[0], n[1], n[2] * Math.PI / 180, largeArc, sweep, at.X, at.Y);
                    break;
            }

            work.AddNumbers(2L * (path.PointCount - counted));
            counted = path.PointCount;

            // Numbers after a move draw lines, and the next numbers still count as coming after the move.
            before = before is 'M' or 'm' && kind == 'l' && command == (before == 'M' ? 'L' : 'l') ? before : command;
            drawn = kind;
        }

        return path.ToPath();
    }

    private static PointD Mirror(PointD point, PointD center) => new((2 * center.X) - point.X, (2 * center.Y) - point.Y);

    private static bool TryReadFlag(ref SvgReader reader, out bool value)
    {
        reader.SkipSpaces();
        value = reader.Current == '1';
        if (reader.Current is not ('0' or '1'))
            return false;
        reader.Position++;
        reader.TryTake(',');
        reader.SkipSpaces();
        return true;
    }
}

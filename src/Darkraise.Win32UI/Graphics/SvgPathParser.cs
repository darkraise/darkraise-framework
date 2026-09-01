namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Parses SVG path <c>d</c> attribute strings and converts them to Direct2D path operations.
/// Handles the SVG command subset used by Lucide icons: M, L, H, V, C, Q, A, Z
/// (both absolute and relative variants).
/// <para>
/// Public because <see cref="Controls.GraphNode.Geometry"/> invites a consumer to supply its own
/// <see cref="Controls.IShapeGeometry"/>, whose <c>Outline</c> is handed an <see cref="IPathBuilder"/>.
/// Without this the only way to author that outline is to hand-call the path primitives.
/// </para>
/// </summary>
public static class SvgPathParser
{
    /// <summary>
    /// Parse an SVG path data string and add the resulting geometry to an <see cref="IPathBuilder"/>.
    /// </summary>
    public static void ParseToPath(IPathBuilder builder, string svgData, float scale)
    {
        if (scale == 1f)
        {
            ParseToPath(builder, svgData);
            return;
        }
        var scaled = new ScaledPathBuilder(builder, scale);
        ParseToPath(scaled, svgData);
    }

    public static void ParseToPath(IPathBuilder builder, string svgData)
    {
        if (string.IsNullOrEmpty(svgData))
            return;

        var tokenizer = new SvgTokenizer(svgData);
        float cx = 0,
            cy = 0;
        float sx = 0,
            sy = 0;
        float lastCx2 = 0,
            lastCy2 = 0;
        char lastCmd = '\0';

        while (tokenizer.HasMore)
        {
            char cmd;
            if (tokenizer.PeekIsCommand())
            {
                cmd = tokenizer.ReadCommand();
            }
            else
            {
                cmd = lastCmd switch
                {
                    'M' => 'L',
                    'm' => 'l',
                    _ => lastCmd,
                };
            }

            bool isRelative = char.IsLower(cmd);
            char cmdUpper = char.ToUpperInvariant(cmd);

            switch (cmdUpper)
            {
                case 'M':
                {
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }
                    builder.MoveTo(x, y);
                    cx = x;
                    cy = y;
                    sx = x;
                    sy = y;

                    lastCmd = cmd;
                    break;
                }
                case 'L':
                {
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }
                    builder.AddLine(cx, cy, x, y);
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }
                case 'H':
                {
                    float x = tokenizer.ReadFloat();
                    if (isRelative)
                        x += cx;
                    builder.AddLine(cx, cy, x, cy);
                    cx = x;
                    lastCmd = cmd;
                    break;
                }
                case 'V':
                {
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                        y += cy;
                    builder.AddLine(cx, cy, cx, y);
                    cy = y;
                    lastCmd = cmd;
                    break;
                }
                case 'C':
                {
                    float x1 = tokenizer.ReadFloat(),
                        y1 = tokenizer.ReadFloat();
                    float x2 = tokenizer.ReadFloat(),
                        y2 = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x1 += cx;
                        y1 += cy;
                        x2 += cx;
                        y2 += cy;
                        x += cx;
                        y += cy;
                    }
                    builder.AddBezier(cx, cy, x1, y1, x2, y2, x, y);
                    lastCx2 = x2;
                    lastCy2 = y2;
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }
                case 'S':
                {
                    float x1,
                        y1;
                    if (lastCmd is 'C' or 'c' or 'S' or 's')
                    {
                        x1 = 2 * cx - lastCx2;
                        y1 = 2 * cy - lastCy2;
                    }
                    else
                    {
                        x1 = cx;
                        y1 = cy;
                    }
                    float x2 = tokenizer.ReadFloat(),
                        y2 = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x2 += cx;
                        y2 += cy;
                        x += cx;
                        y += cy;
                    }
                    builder.AddBezier(cx, cy, x1, y1, x2, y2, x, y);
                    lastCx2 = x2;
                    lastCy2 = y2;
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }
                case 'Q':
                {
                    float qx1 = tokenizer.ReadFloat(),
                        qy1 = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        qx1 += cx;
                        qy1 += cy;
                        x += cx;
                        y += cy;
                    }
                    float cp1x = cx + 2f / 3f * (qx1 - cx),
                        cp1y = cy + 2f / 3f * (qy1 - cy);
                    float cp2x = x + 2f / 3f * (qx1 - x),
                        cp2y = y + 2f / 3f * (qy1 - y);
                    builder.AddBezier(cx, cy, cp1x, cp1y, cp2x, cp2y, x, y);
                    lastCx2 = qx1;
                    lastCy2 = qy1;
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }
                case 'T':
                {
                    float qx1,
                        qy1;
                    if (lastCmd is 'Q' or 'q' or 'T' or 't')
                    {
                        qx1 = 2 * cx - lastCx2;
                        qy1 = 2 * cy - lastCy2;
                    }
                    else
                    {
                        qx1 = cx;
                        qy1 = cy;
                    }
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }
                    float cp1x = cx + 2f / 3f * (qx1 - cx),
                        cp1y = cy + 2f / 3f * (qy1 - cy);
                    float cp2x = x + 2f / 3f * (qx1 - x),
                        cp2y = y + 2f / 3f * (qy1 - y);
                    builder.AddBezier(cx, cy, cp1x, cp1y, cp2x, cp2y, x, y);
                    lastCx2 = qx1;
                    lastCy2 = qy1;
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }
                case 'A':
                {
                    float rx = tokenizer.ReadFloat(),
                        ry = tokenizer.ReadFloat();
                    float xRotation = tokenizer.ReadFloat();
                    bool largeArcFlag = tokenizer.ReadFlag(),
                        sweepFlag = tokenizer.ReadFlag();
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }
                    AddSvgArc(builder, cx, cy, rx, ry, xRotation, largeArcFlag, sweepFlag, x, y);
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }
                case 'Z':
                {
                    builder.CloseFigure();
                    cx = sx;
                    cy = sy;
                    lastCmd = cmd;
                    break;
                }
                default:
                    lastCmd = cmd;
                    break;
            }
        }
    }

    /// <summary>
    /// Convert an SVG endpoint-parameterized arc via <see cref="IPathBuilder"/> bezier approximation.
    /// </summary>
    private static void AddSvgArc(
        IPathBuilder builder,
        float x1,
        float y1,
        float rx,
        float ry,
        float xRotationDeg,
        bool largeArc,
        bool sweep,
        float x2,
        float y2
    )
    {
        if (Math.Abs(x1 - x2) < 1e-6f && Math.Abs(y1 - y2) < 1e-6f)
            return;
        if (rx < 1e-6f || ry < 1e-6f)
        {
            builder.AddLine(x1, y1, x2, y2);
            return;
        }

        rx = Math.Abs(rx);
        ry = Math.Abs(ry);
        double phi = xRotationDeg * Math.PI / 180.0;
        double cosPhi = Math.Cos(phi),
            sinPhi = Math.Sin(phi);
        double dx2 = (x1 - x2) / 2.0,
            dy2 = (y1 - y2) / 2.0;
        double x1p = cosPhi * dx2 + sinPhi * dy2,
            y1p = -sinPhi * dx2 + cosPhi * dy2;
        double rxSq = (double)rx * rx,
            rySq = (double)ry * ry;
        double x1pSq = x1p * x1p,
            y1pSq = y1p * y1p;
        double lambda = x1pSq / rxSq + y1pSq / rySq;
        if (lambda > 1.0)
        {
            var s = Math.Sqrt(lambda);
            rx = (float)(s * rx);
            ry = (float)(s * ry);
            rxSq = (double)rx * rx;
            rySq = (double)ry * ry;
        }
        double num = rxSq * rySq - rxSq * y1pSq - rySq * x1pSq;
        double den = rxSq * y1pSq + rySq * x1pSq;
        double sq = den > 0 ? Math.Sqrt(Math.Max(0, num / den)) : 0;
        if (largeArc == sweep)
            sq = -sq;
        double cxp = sq * rx * y1p / ry,
            cyp = -sq * ry * x1p / rx;
        double centerX = cosPhi * cxp - sinPhi * cyp + (x1 + x2) / 2.0;
        double centerY = sinPhi * cxp + cosPhi * cyp + (y1 + y2) / 2.0;
        double ux = (x1p - cxp) / rx,
            uy = (y1p - cyp) / ry;
        double vx = (-x1p - cxp) / rx,
            vy = (-y1p - cyp) / ry;
        double theta1 = AngleBetween(1, 0, ux, uy);
        double dtheta = AngleBetween(ux, uy, vx, vy);
        if (!sweep && dtheta > 0)
            dtheta -= 2 * Math.PI;
        if (sweep && dtheta < 0)
            dtheta += 2 * Math.PI;

        int segments = (int)Math.Ceiling(Math.Abs(dtheta) / (Math.PI / 2));
        double segmentAngle = dtheta / segments;
        double theta = theta1;
        for (int i = 0; i < segments; i++)
        {
            double t1 = theta,
                t2 = theta + segmentAngle;
            double dt = t2 - t1;
            double alpha = Math.Sin(dt) * (Math.Sqrt(4 + 3 * Math.Pow(Math.Tan(dt / 2), 2)) - 1) / 3.0;
            double cos1 = Math.Cos(t1),
                sin1 = Math.Sin(t1),
                cos2 = Math.Cos(t2),
                sin2 = Math.Sin(t2);
            double ex1 = rx * cos1,
                ey1 = ry * sin1;
            double px1 = cosPhi * ex1 - sinPhi * ey1 + centerX,
                py1 = sinPhi * ex1 + cosPhi * ey1 + centerY;
            double tdx1 = cosPhi * (-rx * sin1) - sinPhi * (ry * cos1),
                tdy1 = sinPhi * (-rx * sin1) + cosPhi * (ry * cos1);
            double ex2 = rx * cos2,
                ey2 = ry * sin2;
            double px2 = cosPhi * ex2 - sinPhi * ey2 + centerX,
                py2 = sinPhi * ex2 + cosPhi * ey2 + centerY;
            double tdx2 = cosPhi * (-rx * sin2) - sinPhi * (ry * cos2),
                tdy2 = sinPhi * (-rx * sin2) + cosPhi * (ry * cos2);
            builder.AddBezier(
                (float)px1,
                (float)py1,
                (float)(px1 + alpha * tdx1),
                (float)(py1 + alpha * tdy1),
                (float)(px2 - alpha * tdx2),
                (float)(py2 - alpha * tdy2),
                (float)px2,
                (float)py2
            );
            theta = t2;
        }
    }

    /// <summary>
    /// Compute the angle between two vectors (ux,uy) and (vx,vy).
    /// </summary>
    private static double AngleBetween(double ux, double uy, double vx, double vy)
    {
        double n = Math.Sqrt(ux * ux + uy * uy) * Math.Sqrt(vx * vx + vy * vy);
        if (n < 1e-10)
            return 0;
        double cos = Math.Clamp((ux * vx + uy * vy) / n, -1, 1);
        double angle = Math.Acos(cos);
        if (ux * vy - uy * vx < 0)
            angle = -angle;
        return angle;
    }

    /// <summary>
    /// Simple tokenizer for SVG path data strings.
    /// Handles numbers (with sign, decimal, and exponent), commands, and whitespace/comma separators.
    /// </summary>
    private ref struct SvgTokenizer
    {
        private ReadOnlySpan<char> _data;
        private int _pos;

        public SvgTokenizer(ReadOnlySpan<char> data)
        {
            _data = data;
            _pos = 0;
        }

        public bool HasMore
        {
            get
            {
                SkipSeparators();
                return _pos < _data.Length;
            }
        }

        public bool PeekIsCommand()
        {
            SkipSeparators();
            if (_pos >= _data.Length)
                return false;
            char c = _data[_pos];
            // A command letter is any ASCII letter except 'e'/'E' (part of exponent in numbers)
            return c is (>= 'A' and <= 'Z' and not 'E') or (>= 'a' and <= 'z' and not 'e');
        }

        public char ReadCommand()
        {
            SkipSeparators();
            return _data[_pos++];
        }

        /// <summary>
        /// Read an arc flag: per the SVG path grammar a flag is exactly one '0' or '1' character,
        /// which may be fused to the following number with no separator ("0150" = flags 0,1 then 50) —
        /// the general float scanner would swallow the digits that follow.
        /// </summary>
        public bool ReadFlag()
        {
            SkipSeparators();
            char c = _data[_pos];
            if (c is not ('0' or '1'))
                throw new FormatException($"Invalid SVG arc flag '{c}' at position {_pos}.");
            _pos++;
            return c == '1';
        }

        public float ReadFloat()
        {
            SkipSeparators();
            int start = _pos;

            // Optional sign
            if (_pos < _data.Length && _data[_pos] is '+' or '-')
                _pos++;

            // Integer part
            while (_pos < _data.Length && char.IsAsciiDigit(_data[_pos]))
                _pos++;

            // Decimal point and fractional part
            if (_pos < _data.Length && _data[_pos] == '.')
            {
                _pos++;
                while (_pos < _data.Length && char.IsAsciiDigit(_data[_pos]))
                    _pos++;
            }

            // Exponent
            if (_pos < _data.Length && _data[_pos] is 'e' or 'E')
            {
                _pos++;
                if (_pos < _data.Length && _data[_pos] is '+' or '-')
                    _pos++;
                while (_pos < _data.Length && char.IsAsciiDigit(_data[_pos]))
                    _pos++;
            }

            return float.Parse(_data[start.._pos], System.Globalization.CultureInfo.InvariantCulture);
        }

        private void SkipSeparators()
        {
            while (_pos < _data.Length)
            {
                char c = _data[_pos];
                if (c is ' ' or '\t' or '\r' or '\n' or ',')
                    _pos++;
                else
                    break;
            }
        }
    }

    private sealed class ScaledPathBuilder(IPathBuilder inner, float s) : IPathBuilder
    {
        public void MoveTo(float x, float y) => inner.MoveTo(x * s, y * s);

        public void LineTo(float x, float y) => inner.LineTo(x * s, y * s);

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) =>
            inner.ArcTo(x * s, y * s, w * s, h * s, startAngle, sweepAngle);

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) =>
            inner.BezierTo(cx1 * s, cy1 * s, cx2 * s, cy2 * s, x * s, y * s);

        public void AddLine(float x1, float y1, float x2, float y2) => inner.AddLine(x1 * s, y1 * s, x2 * s, y2 * s);

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) =>
            inner.AddArc(x * s, y * s, w * s, h * s, startAngle, sweepAngle);

        public void AddEllipse(float x, float y, float w, float h) => inner.AddEllipse(x * s, y * s, w * s, h * s);

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2) =>
            inner.AddBezier(x1 * s, y1 * s, cx1 * s, cy1 * s, cx2 * s, cy2 * s, x2 * s, y2 * s);

        public void AddRoundedRect(float x, float y, float w, float h, float radius) =>
            inner.AddRoundedRect(x * s, y * s, w * s, h * s, radius * s);

        public void CloseFigure() => inner.CloseFigure();

        public void StartFigure() => inner.StartFigure();

        public void Dispose() { }
    }
}

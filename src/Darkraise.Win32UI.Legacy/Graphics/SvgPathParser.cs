namespace Darkraise.Win32UI.Legacy.Graphics;

using Darkraise.Win32UI.Legacy.Core;

/// <summary>
/// Parses SVG path <c>d</c> attribute strings and converts them to GDI+ path operations.
/// Handles the SVG command subset used by Lucide icons: M, L, H, V, C, Q, A, Z
/// (both absolute and relative variants).
/// </summary>
internal static class SvgPathParser
{
    /// <summary>
    /// Parse an SVG path data string and add the resulting geometry to an <see cref="IPathBuilder"/>.
    /// Uses the backend-agnostic <see cref="IPathBuilder"/> API so it works with both GDI+ and D2D.
    /// </summary>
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
        bool figureStarted = false;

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
                    if (figureStarted)
                        builder.StartFigure();
                    builder.MoveTo(x, y);
                    cx = x;
                    cy = y;
                    sx = x;
                    sy = y;
                    figureStarted = true;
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
                    float largeArcFlag = tokenizer.ReadFloat(),
                        sweepFlag = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat(),
                        y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }
                    // For arcs, delegate to the GDI+ native path if available, otherwise approximate
                    if (builder.NativeHandle != IntPtr.Zero)
                        AddSvgArc(builder.NativeHandle, cx, cy, rx, ry, xRotation, largeArcFlag != 0, sweepFlag != 0, x, y);
                    else
                        AddSvgArcViaBuilder(builder, cx, cy, rx, ry, xRotation, largeArcFlag != 0, sweepFlag != 0, x, y);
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
                    figureStarted = false;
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
    /// Parse an SVG path data string and add the resulting geometry to a GDI+ path handle.
    /// </summary>
    public static void ParseToGdiPath(IntPtr path, string svgData)
    {
        if (string.IsNullOrEmpty(svgData))
            return;

        var tokenizer = new SvgTokenizer(svgData);
        float cx = 0,
            cy = 0; // current point
        float sx = 0,
            sy = 0; // start of current subpath (for Z)
        float lastCx2 = 0,
            lastCy2 = 0; // last control point for smooth curves
        char lastCmd = '\0';
        bool figureStarted = false;

        while (tokenizer.HasMore)
        {
            char cmd;
            if (tokenizer.PeekIsCommand())
            {
                cmd = tokenizer.ReadCommand();
            }
            else
            {
                // Implicit repeat of previous command.
                // After M, implicit repeats become L; after m, implicit repeats become l.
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
                case 'M': // moveto
                {
                    float x = tokenizer.ReadFloat();
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }

                    // Each M starts a new subpath
                    if (figureStarted)
                        NativeMethods.GdipStartPathFigure(path);

                    cx = x;
                    cy = y;
                    sx = x;
                    sy = y;
                    figureStarted = true;
                    lastCmd = cmd;
                    break;
                }

                case 'L': // lineto
                {
                    float x = tokenizer.ReadFloat();
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }
                    NativeMethods.GdipAddPathLine(path, cx, cy, x, y);
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }

                case 'H': // horizontal lineto
                {
                    float x = tokenizer.ReadFloat();
                    if (isRelative)
                        x += cx;
                    NativeMethods.GdipAddPathLine(path, cx, cy, x, cy);
                    cx = x;
                    lastCmd = cmd;
                    break;
                }

                case 'V': // vertical lineto
                {
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                        y += cy;
                    NativeMethods.GdipAddPathLine(path, cx, cy, cx, y);
                    cy = y;
                    lastCmd = cmd;
                    break;
                }

                case 'C': // cubic bezier
                {
                    float x1 = tokenizer.ReadFloat();
                    float y1 = tokenizer.ReadFloat();
                    float x2 = tokenizer.ReadFloat();
                    float y2 = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat();
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x1 += cx;
                        y1 += cy;
                        x2 += cx;
                        y2 += cy;
                        x += cx;
                        y += cy;
                    }
                    NativeMethods.GdipAddPathBezier(path, cx, cy, x1, y1, x2, y2, x, y);
                    lastCx2 = x2;
                    lastCy2 = y2;
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }

                case 'S': // smooth cubic bezier
                {
                    // Reflect previous control point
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

                    float x2 = tokenizer.ReadFloat();
                    float y2 = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat();
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x2 += cx;
                        y2 += cy;
                        x += cx;
                        y += cy;
                    }
                    NativeMethods.GdipAddPathBezier(path, cx, cy, x1, y1, x2, y2, x, y);
                    lastCx2 = x2;
                    lastCy2 = y2;
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }

                case 'Q': // quadratic bezier — convert to cubic for GDI+
                {
                    float qx1 = tokenizer.ReadFloat();
                    float qy1 = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat();
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        qx1 += cx;
                        qy1 += cy;
                        x += cx;
                        y += cy;
                    }
                    // Convert quadratic to cubic: CP1 = P0 + 2/3*(Q1-P0), CP2 = P2 + 2/3*(Q1-P2)
                    float cp1x = cx + 2f / 3f * (qx1 - cx);
                    float cp1y = cy + 2f / 3f * (qy1 - cy);
                    float cp2x = x + 2f / 3f * (qx1 - x);
                    float cp2y = y + 2f / 3f * (qy1 - y);
                    NativeMethods.GdipAddPathBezier(path, cx, cy, cp1x, cp1y, cp2x, cp2y, x, y);
                    lastCx2 = qx1;
                    lastCy2 = qy1; // store quadratic CP for T command reflection
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }

                case 'T': // smooth quadratic bezier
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

                    float x = tokenizer.ReadFloat();
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }

                    float cp1x = cx + 2f / 3f * (qx1 - cx);
                    float cp1y = cy + 2f / 3f * (qy1 - cy);
                    float cp2x = x + 2f / 3f * (qx1 - x);
                    float cp2y = y + 2f / 3f * (qy1 - y);
                    NativeMethods.GdipAddPathBezier(path, cx, cy, cp1x, cp1y, cp2x, cp2y, x, y);
                    lastCx2 = qx1;
                    lastCy2 = qy1;
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }

                case 'A': // arc — convert SVG endpoint arc to GDI+ center-parameterized arc
                {
                    float rx = tokenizer.ReadFloat();
                    float ry = tokenizer.ReadFloat();
                    float xRotation = tokenizer.ReadFloat();
                    float largeArcFlag = tokenizer.ReadFloat();
                    float sweepFlag = tokenizer.ReadFloat();
                    float x = tokenizer.ReadFloat();
                    float y = tokenizer.ReadFloat();
                    if (isRelative)
                    {
                        x += cx;
                        y += cy;
                    }

                    AddSvgArc(path, cx, cy, rx, ry, xRotation, largeArcFlag != 0, sweepFlag != 0, x, y);
                    cx = x;
                    cy = y;
                    lastCmd = cmd;
                    break;
                }

                case 'Z': // close path
                {
                    NativeMethods.GdipClosePathFigure(path);
                    cx = sx;
                    cy = sy;
                    figureStarted = false;
                    lastCmd = cmd;
                    break;
                }

                default:
                    // Unknown command — skip
                    lastCmd = cmd;
                    break;
            }
        }
    }

    /// <summary>
    /// Convert an SVG endpoint-parameterized arc via <see cref="IPathBuilder"/> bezier approximation.
    /// Used when no native GDI+ path handle is available (e.g., D2D backend).
    /// </summary>
    private static void AddSvgArcViaBuilder(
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

        // Approximate with bezier segments via IPathBuilder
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
    /// Convert an SVG endpoint-parameterized arc to one or more GDI+ center-parameterized arcs.
    /// Based on the SVG spec appendix F.6.5 conversion algorithm.
    /// </summary>
    private static void AddSvgArc(
        IntPtr path,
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
        // Degenerate cases
        if (Math.Abs(x1 - x2) < 1e-6f && Math.Abs(y1 - y2) < 1e-6f)
            return;
        if (rx < 1e-6f || ry < 1e-6f)
        {
            NativeMethods.GdipAddPathLine(path, x1, y1, x2, y2);
            return;
        }

        rx = Math.Abs(rx);
        ry = Math.Abs(ry);

        double phi = xRotationDeg * Math.PI / 180.0;
        double cosPhi = Math.Cos(phi);
        double sinPhi = Math.Sin(phi);

        // Step 1: compute (x1', y1')
        double dx2 = (x1 - x2) / 2.0;
        double dy2 = (y1 - y2) / 2.0;
        double x1p = cosPhi * dx2 + sinPhi * dy2;
        double y1p = -sinPhi * dx2 + cosPhi * dy2;

        // Step 2: compute (cx', cy')
        double rxSq = (double)rx * rx;
        double rySq = (double)ry * ry;
        double x1pSq = x1p * x1p;
        double y1pSq = y1p * y1p;

        // Ensure radii are large enough (F.6.6.3)
        double lambda = x1pSq / rxSq + y1pSq / rySq;
        if (lambda > 1.0)
        {
            double sqrtLambda = Math.Sqrt(lambda);
            rx = (float)(sqrtLambda * rx);
            ry = (float)(sqrtLambda * ry);
            rxSq = (double)rx * rx;
            rySq = (double)ry * ry;
        }

        double num = rxSq * rySq - rxSq * y1pSq - rySq * x1pSq;
        double den = rxSq * y1pSq + rySq * x1pSq;

        double sq = 0;
        if (den > 0)
        {
            sq = Math.Max(0, num / den);
            sq = Math.Sqrt(sq);
        }

        if (largeArc == sweep)
            sq = -sq;

        double cxp = sq * rx * y1p / ry;
        double cyp = -sq * ry * x1p / rx;

        // Step 3: compute (cx, cy) from (cx', cy')
        double cxd = (x1 + x2) / 2.0;
        double cyd = (y1 + y2) / 2.0;
        double centerX = cosPhi * cxp - sinPhi * cyp + cxd;
        double centerY = sinPhi * cxp + cosPhi * cyp + cyd;

        // Step 4: compute theta1 and dtheta
        double ux = (x1p - cxp) / rx;
        double uy = (y1p - cyp) / ry;
        double vx = (-x1p - cxp) / rx;
        double vy = (-y1p - cyp) / ry;

        double theta1 = AngleBetween(1, 0, ux, uy);
        double dtheta = AngleBetween(ux, uy, vx, vy);

        if (!sweep && dtheta > 0)
            dtheta -= 2 * Math.PI;
        if (sweep && dtheta < 0)
            dtheta += 2 * Math.PI;

        // Convert to GDI+ arc parameters (bounding rect + start/sweep angles in degrees)
        // GDI+ uses a bounding rectangle for the ellipse and angles in degrees.
        // For rotated ellipses, we approximate with bezier segments.
        if (Math.Abs(xRotationDeg) > 1e-6)
        {
            // Rotated ellipse: approximate with cubic bezier segments
            AddArcAsBeziers(path, centerX, centerY, rx, ry, phi, theta1, dtheta);
        }
        else
        {
            // Axis-aligned ellipse: use GDI+ arc directly
            float arcX = (float)(centerX - rx);
            float arcY = (float)(centerY - ry);
            float arcW = rx * 2;
            float arcH = ry * 2;
            float startAngle = (float)(theta1 * 180.0 / Math.PI);
            float sweepAngle = (float)(dtheta * 180.0 / Math.PI);
            NativeMethods.GdipAddPathArc(path, arcX, arcY, arcW, arcH, startAngle, sweepAngle);
        }
    }

    /// <summary>
    /// Approximate a rotated elliptical arc with cubic bezier segments.
    /// </summary>
    private static void AddArcAsBeziers(
        IntPtr path,
        double cx,
        double cy,
        double rx,
        double ry,
        double phi,
        double theta1,
        double dtheta
    )
    {
        // Split into segments of at most PI/2
        int segments = (int)Math.Ceiling(Math.Abs(dtheta) / (Math.PI / 2));
        double segmentAngle = dtheta / segments;

        double cosPhi = Math.Cos(phi);
        double sinPhi = Math.Sin(phi);

        double theta = theta1;
        for (int i = 0; i < segments; i++)
        {
            double t1 = theta;
            double t2 = theta + segmentAngle;
            AddArcBezierSegment(path, cx, cy, rx, ry, cosPhi, sinPhi, t1, t2);
            theta = t2;
        }
    }

    /// <summary>
    /// Convert a single arc segment (up to PI/2) to a cubic bezier on the path.
    /// </summary>
    private static void AddArcBezierSegment(
        IntPtr path,
        double cx,
        double cy,
        double rx,
        double ry,
        double cosPhi,
        double sinPhi,
        double t1,
        double t2
    )
    {
        double dt = t2 - t1;
        double alpha = Math.Sin(dt) * (Math.Sqrt(4 + 3 * Math.Pow(Math.Tan(dt / 2), 2)) - 1) / 3.0;

        double cos1 = Math.Cos(t1);
        double sin1 = Math.Sin(t1);
        double cos2 = Math.Cos(t2);
        double sin2 = Math.Sin(t2);

        // Endpoint 1 (on the ellipse at t1)
        double ex1 = rx * cos1;
        double ey1 = ry * sin1;
        double px1 = cosPhi * ex1 - sinPhi * ey1 + cx;
        double py1 = sinPhi * ex1 + cosPhi * ey1 + cy;

        // Derivative at t1
        double dx1 = -rx * sin1;
        double dy1 = ry * cos1;
        double tdx1 = cosPhi * dx1 - sinPhi * dy1;
        double tdy1 = sinPhi * dx1 + cosPhi * dy1;

        // Endpoint 2 (on the ellipse at t2)
        double ex2 = rx * cos2;
        double ey2 = ry * sin2;
        double px2 = cosPhi * ex2 - sinPhi * ey2 + cx;
        double py2 = sinPhi * ex2 + cosPhi * ey2 + cy;

        // Derivative at t2
        double dx2 = -rx * sin2;
        double dy2 = ry * cos2;
        double tdx2 = cosPhi * dx2 - sinPhi * dy2;
        double tdy2 = sinPhi * dx2 + cosPhi * dy2;

        // Control points
        double cp1x = px1 + alpha * tdx1;
        double cp1y = py1 + alpha * tdy1;
        double cp2x = px2 - alpha * tdx2;
        double cp2y = py2 - alpha * tdy2;

        NativeMethods.GdipAddPathBezier(
            path,
            (float)px1,
            (float)py1,
            (float)cp1x,
            (float)cp1y,
            (float)cp2x,
            (float)cp2y,
            (float)px2,
            (float)py2
        );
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
}

using Darkraise.Layout.Painting;
using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;
using PageCorner = Darkraise.Layout.Painting.CornerRadius;

namespace Darkraise.Win32UI.Controls.Web;

// Borders with unlike sides, as Chrome's BoxBorderPainter draws them: a side is the part of the ring between the border's
// outer and inner edge that lies between the mitres of its two corners.
internal sealed partial class DisplayListPainter
{
    // Sides that are drawn together, clockwise from the first to the last, and whether they end on the mitres they share with
    // the sides beside them or run on to the edge of the box.
    private readonly record struct SideRun(int First, int Last, bool IsRound, bool StartsOnMitre, bool EndsOnMitre);

    private void PaintSides(IDrawingContext context, DisplayRect r, BoxRadii radii, BorderSide[] sides)
    {
        BoxRadii inner = Inset(r, radii, sides, 1).Radii;
        bool[] isDrawn = Array.ConvertAll(sides, side => !side.IsVisible);
        for (int side = 0; side < 4; side++)
        {
            BorderSide next = sides[(side + 1) % 4];
            float alpha = sides[side].Color.A;
            // Around a corner the outer shade of a groove goes on under the inner one and would show through it. Chrome lets it
            // for a side that meets none of its opacity and covers no fainter one.
            bool overlaps = !radii.IsSquare && sides[side].Style is BorderLineStyle.Groove or BorderLineStyle.Ridge;
            bool meetsLike = next.IsVisible && next.Color.A == alpha && (overlaps || !RunsOn(sides, side));
            bool coversFainter = overlaps && Array.Exists(sides, other => other.IsVisible && other.Color.A < alpha);
            if (isDrawn[side] || alpha >= 1 || !(meetsLike || coversFainter))
                continue;
            // Sides of one opacity that meet are drawn opaque into one group, or they would show through each other. The clip
            // keeps the group from being as large as the window.
            uint state = context.SaveState();
            DisplayRect group = Grown(r, 1);
            context.SetClip(group.X, group.Y, group.Width, group.Height, aliased: false);
            context.PushOpacity(alpha);
            PaintAll(alpha);
            context.PopOpacity();
            context.RestoreState(state);
        }
        PaintAll(1);

        // Draws the sides that are left, in a group those of its opacity. The ones that let something show in the corners they
        // share go first, for the others to cover.
        void PaintAll(float opacity)
        {
            foreach (bool covers in (ReadOnlySpan<bool>)[false, true])
                for (int first = 0; first < 4; first++)
                {
                    BorderSide s = sides[first];
                    // Sides that look alike are drawn with the first of them, or their mitres would show as seams.
                    if (
                        isDrawn[first]
                        || (opacity < 1 && s.Color.A != opacity)
                        || Covers(s, opacity) != covers
                        || RunsOn(sides, (first + 3) % 4)
                    )
                        continue;
                    int last = first;
                    while (RunsOn(sides, last % 4))
                        last++;
                    bool isRound = false;
                    for (int side = first; side <= last; side++)
                    {
                        isDrawn[side % 4] = true;
                        isRound |= IsCurved(IsLine(s) ? inner : radii, side);
                    }
                    var run = new SideRun(
                        first,
                        last,
                        isRound,
                        IsCut(s, isRound, first, (first + 3) % 4, opacity),
                        IsCut(s, isRound, last + 1, (last + 1) % 4, opacity)
                    );
                    PaintSideRun(context, r, radii, inner, sides, run, opacity);
                }
        }

        // Whether a side ends on the mitre it shares with the one beside it.
        bool IsCut(BorderSide s, bool isRound, int corner, int beside, float opacity)
        {
            BorderSide other = sides[beside];
            // Under a side that is still to cover their corner it runs on: where each filled half of a pixel, the page would
            // show. A corner that is round inside is deeper than its sides are wide, so there both are cut.
            if (!isDrawn[beside] && Covers(other, opacity) && Corner(inner, corner).IsSquare)
                return false;
            // Lines of one colour run on to the corner of the box, or a seam would show between them.
            bool isOneColour = IsLine(s) && IsLine(other) && other.Color == s.Color;
            return other.Width > 0 && (isRound || !isOneColour);
        }
    }

    private void PaintSideRun(
        IDrawingContext context,
        DisplayRect r,
        BoxRadii radii,
        BoxRadii inner,
        BorderSide[] sides,
        SideRun run,
        float opacity
    )
    {
        BorderSide s = sides[run.First];
        s = s with { Color = s.Color with { A = s.Color.A / opacity } };
        uint state = context.SaveState();
        if (run.IsRound || (IsLine(s) && (run.StartsOnMitre || run.EndsOnMitre)))
        {
            using IPathBuilder clip = context.CreatePath();
            AddSides(clip, r, inner, sides, run, 0, 1);
            context.SetClipPath(clip);
        }
        if (!IsLine(s))
        {
            foreach ((float from, float to, Color color) in Stripes(s, run.First, isRound: !radii.IsSquare))
            {
                using IPathBuilder path = context.CreatePath();
                if (run.IsRound)
                    AddRing(path, r, radii, sides, from, to);
                else
                    AddSides(path, r, inner, sides, run, from, to);
                context.FillPath(path, color);
            }
        }
        else if (run.IsRound)
        {
            // Beside a narrower side the line reaches out of the ring.
            if (Array.Exists(sides, other => other.Width != s.Width))
            {
                using IPathBuilder ring = context.CreatePath();
                AddRing(ring, r, radii, sides, 0, 1);
                context.SetClipPath(ring);
            }
            PaintDashedOutline(context, r, radii, sides, s);
        }
        else
        {
            if (!radii.IsSquare)
                ClipTo(context, r, radii);
            PaintLine(context, r, s, run.First);
        }
        context.RestoreState(state);
    }

    // Whether a side ends in a round corner. Chrome asks that of a dashed or dotted one by the border's inner edge: a radius no
    // larger than the border is wide leaves the line straight, and only the outer edge cuts it.
    private static bool IsCurved(BoxRadii radii, int side) => !Corner(radii, side).IsSquare || !Corner(radii, side + 1).IsSquare;

    // Whether a side, in a group of an opacity or in none (1), hides all that was drawn in its place before it.
    private static bool Covers(BorderSide side, float opacity) =>
        !IsLine(side) && side.Style != BorderLineStyle.Double && (side.Color.A == opacity || ToColor(side.Color).A == 255);

    // Whether a side and the next one, clockwise, are one line around their corner. A bevel has one shade at the left and top,
    // and another at the right and bottom.
    private static bool RunsOn(BorderSide[] sides, int side)
    {
        BorderSide next = sides[(side + 1) % 4];
        return sides[side].IsVisible && next.IsVisible && AreOneLine(sides[side], next, shadesAgree: side is 1 or 3);
    }

    // Whether two sides can be filled as one; those of two stripes only if the stripes are as wide.
    private static bool AreOneLine(BorderSide a, BorderSide b, bool shadesAgree) =>
        a.Color == b.Color
        && a.Style == b.Style
        && a.Style switch
        {
            BorderLineStyle.Solid => true,
            BorderLineStyle.Double => a.Width == b.Width,
            BorderLineStyle.Inset or BorderLineStyle.Outset => shadesAgree,
            BorderLineStyle.Groove or BorderLineStyle.Ridge => shadesAgree && a.Width == b.Width,
            _ => false,
        };

    private static void FillRing(
        IDrawingContext context,
        DisplayRect r,
        BoxRadii radii,
        BorderSide[] sides,
        float from,
        float to,
        Color color
    )
    {
        using IPathBuilder path = context.CreatePath();
        AddRing(path, r, radii, sides, from, to);
        context.FillPath(path, color);
    }

    // The ring between two fractions of the sides' widths, for an even-odd fill.
    private static void AddRing(IPathBuilder path, DisplayRect r, BoxRadii radii, BorderSide[] sides, float from, float to)
    {
        (DisplayRect outer, BoxRadii outerRadii) = Inset(r, radii, sides, from);
        (DisplayRect inner, BoxRadii innerRadii) = Inset(r, radii, sides, to);
        AddBox(path, outer, outerRadii);
        if (!inner.IsEmpty)
            AddBox(path, inner, innerRadii);
    }

    // The rounded rectangle a fraction of each side's width in from the border's outer edge.
    private static (DisplayRect Rect, BoxRadii Radii) Inset(DisplayRect r, BoxRadii radii, BorderSide[] sides, float f)
    {
        float top = sides[0].Width * f;
        float right = sides[1].Width * f;
        float bottom = sides[2].Width * f;
        float left = sides[3].Width * f;
        return (
            new DisplayRect(r.X + left, r.Y + top, Math.Max(0, r.Width - left - right), Math.Max(0, r.Height - top - bottom)),
            Shrink(radii, top, right, bottom, left)
        );
    }

    // What a run takes of the border between two fractions of its width: along the one from the run's first corner to its last,
    // and back along the other.
    private static void AddSides(
        IPathBuilder path,
        DisplayRect r,
        BoxRadii inner,
        BorderSide[] sides,
        SideRun run,
        float from,
        float to
    )
    {
        for (int corner = run.First; corner <= run.Last + 1; corner++)
        {
            (float x, float y) = Mitre(corner, from);
            if (corner == run.First)
                path.MoveTo(x, y);
            else
                path.LineTo(x, y);
        }
        for (int corner = run.Last + 1; corner >= run.First; corner--)
        {
            (float x, float y) = Mitre(corner, to);
            path.LineTo(x, y);
        }
        path.CloseFigure();

        // The point of a corner's mitre a fraction of the widths in.
        (float X, float Y) Mitre(int corner, float f)
        {
            // A transparent side keeps its corners: page authors draw triangles with three of them.
            float before = corner > run.First || run.StartsOnMitre ? sides[(corner + 3) % 4].Width : 0;
            float after = corner <= run.Last || run.EndsOnMitre ? sides[corner % 4].Width : 0;
            (float across, float down) = corner % 2 == 0 ? (before, after) : (after, before);
            PageCorner round = Corner(inner, corner);
            // Past an inner corner that is round, on to the chord of its curve, which is past all of the ring.
            if (f == 1 && !round.IsSquare && across + down > 0)
                f += 1 / (across / round.X + down / round.Y);
            return (
                corner % 4 is 0 or 3 ? r.X + across * f : r.Right - across * f,
                corner % 4 is 0 or 1 ? r.Y + down * f : r.Bottom - down * f
            );
        }
    }

    // The corners clockwise from the top left one, at which the side of the same number starts.
    private static PageCorner Corner(BoxRadii radii, int corner) =>
        (corner % 4) switch
        {
            0 => radii.TopLeft,
            1 => radii.TopRight,
            2 => radii.BottomRight,
            _ => radii.BottomLeft,
        };
}

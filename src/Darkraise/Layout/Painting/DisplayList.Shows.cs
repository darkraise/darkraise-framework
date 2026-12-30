using System.Numerics;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

public sealed partial class DisplayList
{
    // How far a box may go over an edge and be whole: layout and scrolling round in float.
    private const float Slack = 0.5f;

    // Whether an element's whole border box is inside the viewport and every clip around it, and its content box, in the
    // viewport's coordinates, on top at its middle and corners. What lies between those points over the box is not seen.
    internal bool ShowsWhole(HtmlElement element, DisplayRect content)
    {
        if (!IsInEveryClip(element))
            return false;
        float insetX = Math.Min(1, content.Width / 2);
        float insetY = Math.Min(1, content.Height / 2);
        (float left, float right) = (content.X + insetX, content.Right - insetX);
        (float top, float bottom) = (content.Y + insetY, content.Bottom - insetY);
        return ShowsMiddle(element, content)
            && !IsCovered(element, left, top)
            && !IsCovered(element, right, top)
            && !IsCovered(element, left, bottom)
            && !IsCovered(element, right, bottom);
    }

    // Whether something lies over an element at a point. A corner that the element's radius, or a clip's, rounds off is none of
    // its area, so nothing covers it there.
    private bool IsCovered(HtmlElement element, float x, float y) =>
        HitTest(x, y) != element && HitTest(x, y, other => other != element) == element;

    // Whether an element is on top at the middle of what the viewport has of its box.
    internal bool ShowsMiddle(HtmlElement element, DisplayRect box)
    {
        if (box.X > Width || box.Right < 0 || box.Y > Height || box.Bottom < 0)
            return false;
        DisplayRect part = Common(box, new DisplayRect(0, 0, Width, Height));
        return HitTest(part.X + part.Width / 2, part.Y + part.Height / 2) == element;
    }

    private bool IsInEveryClip(HtmlElement element)
    {
        int region = Array.FindIndex(_hits, hit => hit.Element == element);
        if (region < 0)
            return false;
        var states = new Stack<(Matrix3x2 Matrix, DisplayRect Clip)>();
        Matrix3x2 matrix = Matrix3x2.Identity;
        var clip = new DisplayRect(0, 0, Width, Height);
        for (int i = 0; i < _hits[region].Index; i++)
        {
            switch (_items[i])
            {
                case PushClipItem pushed:
                    states.Push((matrix, clip));
                    clip = Common(clip, Around(pushed.Bounds, matrix));
                    break;
                case PushScrollItem scroll:
                    states.Push((matrix, clip));
                    clip = Common(clip, Around(scroll.Viewport, matrix));
                    break;
                case PushTransformItem transform:
                    states.Push((matrix, clip));
                    matrix = transform.Transform * matrix;
                    break;
                case PushOpacityItem or PushTextClipItem or PushLayerItem:
                    states.Push((matrix, clip));
                    break;
                case PopItem when states.Count > 0:
                    (matrix, clip) = states.Pop();
                    break;
            }
        }
        DisplayRect box = Around(_hits[region].Bounds, matrix);
        return box.X >= clip.X - Slack
            && box.Y >= clip.Y - Slack
            && box.Right <= clip.Right + Slack
            && box.Bottom <= clip.Bottom + Slack;
    }

    private static DisplayRect Common(DisplayRect a, DisplayRect b)
    {
        (float x, float y) = (Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        return new DisplayRect(x, y, Math.Max(0, Math.Min(a.Right, b.Right) - x), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - y));
    }

    // The upright rectangle around a transformed one.
    private static DisplayRect Around(DisplayRect r, Matrix3x2 matrix)
    {
        if (matrix.IsIdentity)
            return r;
        Vector2 a = Vector2.Transform(new Vector2(r.X, r.Y), matrix);
        Vector2 b = Vector2.Transform(new Vector2(r.Right, r.Y), matrix);
        Vector2 c = Vector2.Transform(new Vector2(r.X, r.Bottom), matrix);
        Vector2 d = b + c - a;
        Vector2 from = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        Vector2 to = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return new DisplayRect(from.X, from.Y, to.X - from.X, to.Y - from.Y);
    }
}

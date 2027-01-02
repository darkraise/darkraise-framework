using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

// Lays out and paints a snippet with the box font, and finds items in the result.
internal static class Paint
{
    internal static (HtmlDocument Document, DisplayList List) Load(
        string html,
        float width = 1280,
        float height = 800,
        Func<HtmlElement, ImageSize?>? images = null,
        ImageSize? background = null,
        double devicePixelRatio = 1
    )
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            html,
            width,
            height,
            images: images,
            background: background,
            devicePixelRatio: devicePixelRatio
        );
        return (document, layout.Paint());
    }

    internal static string? Id(DisplayItem item) => item.Element?.Id;

    internal static T Single<T>(DisplayList list, string id)
        where T : DisplayItem => Assert.Single(list.Items.OfType<T>(), item => Id(item) == id);

    internal static int IndexOf(DisplayList list, DisplayItem item)
    {
        for (int i = 0; i < list.Items.Count; i++)
            if (ReferenceEquals(list.Items[i], item))
                return i;
        throw new InvalidOperationException("The item is not in the list.");
    }

    // The groups open around an item, outermost first.
    internal static List<DisplayItem> Enclosing(DisplayList list, DisplayItem item)
    {
        var open = new List<DisplayItem>();
        foreach (DisplayItem current in list.Items)
        {
            if (ReferenceEquals(current, item))
                return open;
            if (current is PushClipItem or PushScrollItem or PushOpacityItem or PushTransformItem or PushLayerItem)
                open.Add(current);
            else if (current is PopItem)
                open.RemoveAt(open.Count - 1);
        }
        throw new InvalidOperationException("The item is not in the list.");
    }

    // Every group start has its pop, and no pop comes without one.
    internal static void AssertBalanced(DisplayList list)
    {
        int depth = 0;
        foreach (DisplayItem item in list.Items)
        {
            if (
                item
                is PushClipItem
                    or PushTextClipItem
                    or PushScrollItem
                    or PushOpacityItem
                    or PushTransformItem
                    or PushLayerItem
            )
                depth++;
            else if (item is PopItem)
            {
                depth--;
                Assert.True(depth >= 0, "a pop without a group");
            }
        }
        Assert.Equal(0, depth);
    }
}

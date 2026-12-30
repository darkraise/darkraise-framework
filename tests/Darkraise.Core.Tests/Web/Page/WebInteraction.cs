using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Pages driven as a control drives them: markup loaded through a manual host, then pointer, key and text input.
internal static class WebInteraction
{
    internal static WebPageOptions Options(
        IFieldEditorHost? editor = null,
        double width = 800,
        double height = 600,
        IResourceLoader? loader = null
    ) =>
        new()
        {
            TextMeasurer = WebUnitLayout.Measurer(),
            ResourceLoader = loader ?? LocalResourceLoader.Instance,
            Media = new CssMedia { ViewportWidth = width, ViewportHeight = height },
            FieldEditor = editor,
        };

    // Markup loaded and painted once.
    internal static (WebPage Page, ManualWebHost Host) Open(string html, WebPageOptions? options = null)
    {
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(options ?? Options(), host);
        Task<WebLoadResult> load = page.LoadHtml(html, AppContext.BaseDirectory);
        host.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);
        Assert.NotNull(page.Update());
        return (page, host);
    }

    // A point a quarter into a character of the first painted run holding the text: the caret goes before it.
    internal static (float X, float Y) At(WebPage page, string text, int index)
    {
        foreach (TextRunItem run in page.Frame!.Items.OfType<TextRunItem>())
        {
            int start = run.Text.IndexOf(text, StringComparison.Ordinal);
            if (start < 0)
                continue;
            float x = run.X;
            for (int i = 0; i < start + index; i++)
                x += run.Advances[i];
            return (x + run.Advances[start + index] / 4, run.Baseline - 2);
        }
        throw new InvalidOperationException($"No painted run holds \"{text}\".");
    }

    internal static HtmlElement Element(WebPage page, string selector) =>
        page.Document!.QuerySelector(selector) ?? throw new InvalidOperationException($"No element {selector}.");

    internal static LayoutRect Box(WebPage page, string selector) =>
        page.Layout!.BorderBox(Element(page, selector)) ?? throw new InvalidOperationException($"{selector} has no box.");

    internal static (float X, float Y) Centre(WebPage page, string selector)
    {
        LayoutRect box = Box(page, selector);
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    internal static bool Down(
        WebPage page,
        (float X, float Y) at,
        int clicks = 1,
        WebModifiers modifiers = WebModifiers.None,
        WebPointerButton button = WebPointerButton.Primary
    ) => page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, at.X, at.Y, button, modifiers, clicks));

    internal static bool Move(WebPage page, (float X, float Y) at, WebPointerButton button = WebPointerButton.None) =>
        page.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, at.X, at.Y, button));

    internal static bool Up(
        WebPage page,
        (float X, float Y) at,
        WebModifiers modifiers = WebModifiers.None,
        WebPointerButton button = WebPointerButton.Primary
    ) => page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, at.X, at.Y, button, modifiers));

    internal static void Click(
        WebPage page,
        (float X, float Y) at,
        int clicks = 1,
        WebModifiers modifiers = WebModifiers.None,
        WebPointerButton button = WebPointerButton.Primary
    )
    {
        Down(page, at, clicks, modifiers, button);
        Up(page, at, modifiers, button);
    }

    // Every press of a double or triple click, as a user's hand sends them.
    internal static void Clicks(WebPage page, (float X, float Y) at, int count)
    {
        for (int click = 1; click <= count; click++)
            Click(page, at, click);
    }

    internal static void Click(WebPage page, string selector) => Click(page, Centre(page, selector));

    internal static void Drag(WebPage page, (float X, float Y) from, (float X, float Y) to)
    {
        Down(page, from);
        Move(page, to, WebPointerButton.Primary);
        Up(page, to);
    }

    internal static bool Key(WebPage page, string key, WebModifiers modifiers = WebModifiers.None, int? code = null) =>
        page.DispatchKey(new WebKeyEvent(key, modifiers) { KeyCode = code });

    internal static bool Wheel(WebPage page, (float X, float Y) at, float deltaY) =>
        page.DispatchPointer(new WebPointerEvent(WebPointerAction.Wheel, at.X, at.Y) { DeltaY = deltaY });

    // The events the page fired, as "type id" (or the tag name for an element without an id).
    internal static List<string> RecordEvents(WebPage page)
    {
        var events = new List<string>();
        page.EventDispatched += (element, type) =>
            events.Add($"{type} {(element.Id is { Length: > 0 } id ? id : element.LocalName)}");
        return events;
    }

    internal static string Computed(WebPage page, string selector, string property) =>
        page.Styles!.GetComputedStyle(Element(page, selector)).GetPropertyValue(property);
}

// Records what a page asks of the host's field editor.
internal sealed class RecordingEditor : IFieldEditorHost
{
    internal List<string> Calls { get; } = [];

    // What the host does as the page closes its editor.
    internal Action<FormFieldState>? Closing { get; set; }

    internal FieldEditorPlacement? Placement { get; private set; }

    public void OpenEditor(FormFieldState field, FieldEditorPlacement placement)
    {
        Placement = placement;
        Calls.Add($"{(placement.IsHidden ? "hide" : "open")} {field.Element.Id}");
    }

    public void CloseEditor(FormFieldState field)
    {
        Closing?.Invoke(field);
        Calls.Add($"close {field.Element.Id}");
    }

    public void OpenOptions(FormFieldState field, DisplayRect bounds) =>
        Calls.Add($"options {field.Element.Id} {bounds.Width > 0 && bounds.Height > 0}");
}

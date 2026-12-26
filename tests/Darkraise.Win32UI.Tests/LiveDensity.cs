namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Compares a window whose density changed live, by the pass a shown window runs, with the same window built at that
/// density: every control's settings and bounds, then every drawing call. Use it from the "ThemeManager" collection.
/// </summary>
internal static class LiveDensity
{
    private static readonly (Density From, Density To)[] Changes =
    [
        (Density.Compact, Density.Spacious),
        (Density.Spacious, Density.Compact),
    ];

    /// <summary>Asserts that a control changed live, in a window of its own, looks like a new one.</summary>
    internal static void AssertFollows(Func<Control> build, int width = 900, int height = 600) =>
        AssertWindowFollows(
            () =>
            {
                var window = new Window();
                window.Add(build());
                return window;
            },
            width,
            height
        );

    /// <summary>As <see cref="AssertFollows"/>, for a window that builds its own content.</summary>
    internal static void AssertWindowFollows(Func<Window> build, int width = 900, int height = 600)
    {
        foreach (var (from, to) in Changes)
        {
            ThemeManager.SetDensity(from);
            var live = build();
            var old = Show(live, width, height);
            ThemeManager.SetDensity(to);
            live.OnThemeChanged();
            var changed = Show(live, width, height);
            var fresh = Show(build(), width, height);

            Assert.NotEqual(old, fresh);
            Assert.Equal(fresh, changed);
        }
    }

    // Laid out, painted and laid out again: a few controls learn a size while they paint.
    private static List<string> Show(Window window, int width, int height)
    {
        window.ArrangeForHostTest(width, height);
        Paint(window);
        window.ArrangeForHostTest(width, height);
        var lines = new List<string>();
        foreach (var child in window.Children)
            Describe(child, child.GetType().Name, lines);
        lines.AddRange(Paint(window));
        return lines;
    }

    private static void Describe(Control control, string path, List<string> lines)
    {
        string spacing = control.Layout is StackLayout stack ? $" gap {stack.Spacing}" : "";
        lines.Add(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{path}: {control.Bounds} {control.Padding} {control.Margin} min {control.MinWidth},{control.MinHeight}{spacing}"
            )
        );
        if (control is not ContainerControl container)
            return;
        for (int i = 0; i < container.Children.Count; i++)
            Describe(container.Children[i], $"{path}/{i}{container.Children[i].GetType().Name}", lines);
    }

    private static List<string> Paint(Window window)
    {
        var lines = new List<string>();
        foreach (var child in window.Children)
        {
            if (!child.Visible)
                continue;
            var context = new RecordingDrawingContext();
            child.RenderForHostTest(context, child.Width, child.Height);
            lines.AddRange(context.Rects.Select(rect => rect.ToString()));
            lines.AddRange(context.Texts.Select(text => text.ToString()));
            lines.AddRange(context.Clips.Select(clip => clip.ToString()));
        }
        return lines;
    }
}

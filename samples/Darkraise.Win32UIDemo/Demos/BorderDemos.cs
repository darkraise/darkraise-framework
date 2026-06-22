namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class BorderDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Border",
            IconKind.Square,
            () =>
                Page(
                    "Border",
                    "Single-child border primitive. Per-edge BorderThickness, BorderColor, and a CornerRadius "
                        + "that defaults to the theme radius when left unset. Uniform borders honour the radius; "
                        + "per-edge (non-uniform) borders render with square corners.",
                    Build()
                )
        );
    }

    private static Border Swatch(
        string text,
        BorderThickness thickness,
        Color? color = null,
        int? radius = null,
        Color? background = null
    )
    {
        var b = new Border
        {
            BorderThickness = thickness,
            Padding = new Padding(16),
            Child = new Label { Text = text },
        };
        if (color is { } c)
            b.BorderColor = c;
        if (radius is { } r)
            b.CornerRadius = r;
        if (background is { } bg)
            b.Background = bg;
        return b;
    }

    private static Control Build()
    {
        var accent = ThemeManager.Current.Primary.Base;
        var destructive = ThemeManager.Current.Destructive.Base;
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Default — uniform 1px, neutral colour, theme radius",
                """
                new Border { Padding = new Padding(16), Child = new Label { Text = "Default" } }
                """,
                WrapRow(Swatch("Default", new BorderThickness(1)))
            )
        );

        stack.Add(
            Section(
                "Border colour (BorderColor)",
                """
                new Border { BorderColor = ThemeManager.Current.Primary.Base, /* … */ }
                """,
                WrapRow(
                    Swatch("Neutral", new BorderThickness(1)),
                    Swatch("Accent", new BorderThickness(1), color: accent),
                    Swatch("Destructive", new BorderThickness(1), color: destructive)
                )
            )
        );

        stack.Add(
            Section(
                "Corner radius (CornerRadius — null = theme default)",
                """
                new Border { Radius = CornerRadius.Zero, /* … */ }      // square
                new Border { Radius = new CornerRadius(12), /* … */ }   // explicit
                new Border { /* Radius unset */ /* … */ }              // theme default
                new Border { Radius = new CornerRadius(999), /* … */ }  // pill
                """,
                WrapRow(
                    Swatch("Square", new BorderThickness(1), radius: 0),
                    Swatch("Radius 12", new BorderThickness(1), radius: 12),
                    Swatch("Theme default", new BorderThickness(1)),
                    Swatch("Pill", new BorderThickness(1), radius: 999)
                )
            )
        );

        stack.Add(
            Section(
                "Per-edge thickness (BorderThickness — square corners)",
                """
                new Border { Thickness = new BorderThickness(0, 0, 0, 2) }       // bottom underline
                new Border { Thickness = new BorderThickness(4, 0, 0, 0), BorderColor = accent } // left rail
                new Border { Thickness = new BorderThickness(3) }                // thick uniform
                new Border { Thickness = new BorderThickness(1, 4) }             // 1px L/R, 4px T/B
                """,
                WrapRow(
                    Swatch("Bottom 2px", new BorderThickness(0, 0, 0, 2)),
                    Swatch("Left rail 4px", new BorderThickness(4, 0, 0, 0), color: accent),
                    Swatch("Uniform 3px", new BorderThickness(3)),
                    Swatch("H1 / V4", new BorderThickness(1, 4))
                )
            )
        );

        stack.Add(
            Section(
                "With background fill (Background)",
                """
                new Border { Background = ThemeManager.Current.Surface2, BorderColor = accent, /* … */ }
                """,
                WrapRow(Swatch("Filled", new BorderThickness(1), color: accent, background: ThemeManager.Current.Surface2))
            )
        );

        return stack;
    }
}

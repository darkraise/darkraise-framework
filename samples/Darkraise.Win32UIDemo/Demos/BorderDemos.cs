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
                    "The Border control is a single-child border primitive. Its BorderColor, per-edge "
                        + "BorderThickness, and theme-defaulting CornerRadius are universal knobs on the Control "
                        + "base, so the SAME three properties work on any box-model control (shown below on Card, "
                        + "Panel, and Box). Uniform borders honour the radius; per-edge borders render square corners.",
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

    // ── Universal knobs: BorderColor / BorderThickness / CornerRadius live on the Control base, so the
    //    same three properties work on ANY box-model control — shown here on Card, Panel, and Box. ──

    private static Control Knob(Control c, Color? color = null, BorderThickness? thickness = null, int? radius = null)
    {
        if (color is { } col)
            c.BorderColor = col;
        if (thickness is { } t)
            c.BorderThickness = t;
        if (radius is { } r)
            c.CornerRadius = r;
        return c;
    }

    private static Card SampleCard(string text)
    {
        var c = new Card();
        c.Add(new Label { Text = text });
        return c;
    }

    private static Panel SamplePanel(string text)
    {
        var p = new Panel { Surface = SurfaceLevel.Surface2, Padding = new Padding(16) };
        p.Add(new Label { Text = text });
        return p;
    }

    private static LPC.Box SampleBox(string text)
    {
        var b = new LPC.Box { Spacing = LPC.Box.BoxPadding.Md, Variant = LPC.Box.BoxSurfaceVariant.Muted };
        b.Add(new Label { Text = text });
        return b;
    }

    private static Control Build()
    {
        var accent = ThemeManager.Current.Primary.Base;
        var destructive = ThemeManager.Current.Destructive.Base;
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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
                new Border { CornerRadius = 0, /* … */ }     // square
                new Border { CornerRadius = 12, /* … */ }    // explicit
                new Border { /* CornerRadius unset */ }      // theme default
                new Border { CornerRadius = 999, /* … */ }   // pill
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
                new Border { BorderThickness = new BorderThickness(0, 0, 0, 2) }  // bottom underline
                new Border { BorderThickness = new BorderThickness(4, 0, 0, 0), BorderColor = accent } // left rail
                new Border { BorderThickness = new BorderThickness(3) }           // thick uniform
                new Border { BorderThickness = new BorderThickness(1, 4) }        // 1px L/R, 4px T/B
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
                "With background fill + thick rounded border",
                """
                new Border { Background = ThemeManager.Current.Surface2, BorderColor = accent, /* … */ }
                // A thick border + rounded corners keeps a uniform width with rounded INNER corners.
                """,
                WrapRow(
                    Swatch("Filled", new BorderThickness(1), color: accent, background: ThemeManager.Current.Surface2),
                    Swatch(
                        "Thick 3px",
                        new BorderThickness(3),
                        color: accent,
                        radius: 12,
                        background: ThemeManager.Current.Surface2
                    ),
                    Swatch(
                        "Thick 6px",
                        new BorderThickness(6),
                        color: accent,
                        radius: 16,
                        background: ThemeManager.Current.Surface2
                    )
                )
            )
        );

        var success = ThemeManager.Current.Success.Base;

        stack.Add(
            Section(
                "Universal — BorderColor on any control",
                """
                var card = new Card();   card.BorderColor = accent;        // recolours its border
                var panel = new Panel(); panel.BorderColor = destructive;  // adds a 1px edge where it had none
                var box = new Box();     box.BorderColor = success;
                """,
                WrapRow(
                    Knob(SampleCard("Card"), color: accent),
                    Knob(SamplePanel("Panel"), color: destructive),
                    Knob(SampleBox("Box"), color: success)
                )
            )
        );

        stack.Add(
            Section(
                "Universal — BorderThickness (per-edge) on any control",
                """
                card.BorderThickness = new BorderThickness(4, 0, 0, 0);  // left accent rail
                panel.BorderThickness = new BorderThickness(0, 0, 0, 3); // bottom underline
                box.BorderThickness = new BorderThickness(3);            // uniform 3px
                """,
                WrapRow(
                    Knob(SampleCard("Left rail"), color: accent, thickness: new BorderThickness(4, 0, 0, 0)),
                    Knob(SamplePanel("Bottom"), color: accent, thickness: new BorderThickness(0, 0, 0, 3)),
                    Knob(SampleBox("Uniform 3px"), color: accent, thickness: new BorderThickness(3))
                )
            )
        );

        stack.Add(
            Section(
                "Universal — CornerRadius on any control",
                """
                card.CornerRadius = 0;    // square
                panel.CornerRadius = 14;  // rounded
                box.CornerRadius = 999;   // pill
                """,
                WrapRow(
                    Knob(SampleCard("Square"), radius: 0),
                    Knob(SamplePanel("Radius 14"), radius: 14),
                    Knob(SampleBox("Pill"), radius: 999)
                )
            )
        );

        return stack;
    }
}

namespace Darkraise.Win32UIDemo.Demos;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class FontDemos
{
    private static readonly string[] Families = ["Segoe UI", "Georgia", "Consolas", "Verdana", "Cascadia Mono"];

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Font",
            IconKind.Type,
            () =>
                Page(
                    "Font",
                    "App-wide UI font family, set through ThemeManager.SetFontFamily and saved with the theme. "
                        + "A family that is not installed is ignored, so the override stays unset.",
                    BuildFont()
                )
        );
    }

    private static Control BuildFont()
    {
        var card = new Card();

        var combo = new ComboBox { Width = 200 };
        combo.Items.AddRange(Families);
        combo.SelectionChanged += _ =>
        {
            if (combo.SelectedItem is { } family)
                ThemeManager.SetFontFamily(family);
        };
        var reset = new Button { Text = "Reset" };
        reset.Click += () => ThemeManager.SetFontFamily(null);

        var controls = new LPC.Inline { Gap = LPC.StackGap.Sm };
        controls.Add(combo);
        controls.Add(reset);
        controls.Add(new OverrideLabel());
        card.Add(controls);

        var buttons = new LPC.Inline { Gap = LPC.StackGap.Sm };
        buttons.Add(new Button { Text = "OK" });
        buttons.Add(new Button { Text = "Apply changes" });
        buttons.Add(new Button { Text = "Discard every pending change" });
        card.Add(buttons);

        card.Add(new Label { Text = "Caption size sample", FontSizeKind = FontSize.Caption });
        card.Add(new Label { Text = "Body size sample", FontSizeKind = FontSize.Body });
        card.Add(new Label { Text = "Heading size sample", FontSizeKind = FontSize.Heading });
        card.Add(new TextBox { Placeholder = "A text box follows the family too", Width = 280 });

        card.Add(new Label { Text = "The mono token (FontFamilyMono) is deliberately unaffected by this axis.", Wrap = true });
        return card;
    }

    // Follows a static event, so it must unsubscribe when the page is torn down or the event would pin it.
    private sealed class OverrideLabel : Label
    {
        public OverrideLabel()
        {
            Refresh();
            ThemeManager.TokensChanged += Refresh;
        }

        private void Refresh() => Text = $"Override: {ThemeManager.FontFamilyOverride ?? "(none)"}";

        protected override void OnDisposing()
        {
            ThemeManager.TokensChanged -= Refresh;
            base.OnDisposing();
        }
    }
}

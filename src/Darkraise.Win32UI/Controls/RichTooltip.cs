namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Fills a plain <see cref="Tooltip"/> with a richer layout: a bold title with an optional shortcut chip, one line of
/// description and an optional illustration, at a fixed width. The tooltip keeps its own dwell, cursor anchoring,
/// warm chain and dismissal; this only builds what it shows.
/// </summary>
public static class RichTooltip
{
    /// <summary>The popup's outer width, insets included.</summary>
    public const int Width = 264;

    /// <summary>Attaches a rich tooltip to <paramref name="target"/> and returns it; the caller keeps the reference
    /// to retarget or detach it, exactly as with a plain <see cref="Tooltip"/>.</summary>
    public static Tooltip Attach(
        Control target,
        string title,
        string? shortcut = null,
        string? description = null,
        Control? illustration = null
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(title);

        var tokens = ThemeManager.Current;
        var insets = new Padding(tokens.SpacingSm);
        var tip = new Tooltip
        {
            ContentInsets = insets,
            MaxWidth = Width,
            Content = BuildContent(tokens, title, shortcut, description, illustration, Width - insets.Horizontal),
        };
        tip.Target = target;
        return tip;
    }

    private static StackPanel BuildContent(
        ThemeTokens tokens,
        string title,
        string? shortcut,
        string? description,
        Control? illustration,
        int contentWidth
    )
    {
        var root = new StackPanel { Gap = StackGap.Xs, Width = contentWidth };

        var header = new DockPanel();
        if (!string.IsNullOrEmpty(shortcut))
        {
            var chip = new Kbd { Text = shortcut, Size = Kbd.KbdSize.Sm };
            header.Add(chip);
            header.SetDock(chip, DockPosition.Right);
        }
        header.Add(
            new Label
            {
                Text = title,
                FontSizeKind = FontSize.Sm,
                FontWeight = tokens.FontWeightBold,
            }
        );
        root.Add(header);

        if (!string.IsNullOrEmpty(description))
            root.Add(
                new Label
                {
                    Text = description,
                    FontSizeKind = FontSize.Sm,
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            );

        if (illustration is not null)
            root.Add(illustration);

        return root;
    }
}

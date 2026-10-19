namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Fills a plain <see cref="Tooltip"/> with a richer layout: a bold title with an optional shortcut chip, a description
/// that wraps within the fixed width, and an optional illustration. The tooltip keeps its own dwell, cursor anchoring,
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

        var titleLabel = new Label
        {
            Text = title,
            FontSizeKind = FontSize.Sm,
            Wrap = true,
        };
        var tip = new RichTip(BuildContent(titleLabel, shortcut, description, illustration), titleLabel);
        tip.Target = target;
        return tip;
    }

    private static StackPanel BuildContent(Label title, string? shortcut, string? description, Control? illustration)
    {
        var root = new StackPanel { Gap = StackGap.Xs };

        var header = new DockPanel();
        if (!string.IsNullOrEmpty(shortcut))
        {
            var chip = new Kbd { Text = shortcut, Size = Kbd.KbdSize.Sm };
            header.Add(chip);
            header.SetDock(chip, DockPosition.Right);
        }
        header.Add(title);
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

    /// <summary>
    /// The insets, the content width and the title weight come from the theme, so they are read again before every
    /// open and on every theme change: a density switch after <see cref="Attach"/> reaches the next showing.
    /// </summary>
    private sealed class RichTip : Tooltip
    {
        private readonly StackPanel _root;
        private readonly Label _title;

        public RichTip(StackPanel root, Label title)
        {
            _root = root;
            _title = title;
            MaxWidth = RichTooltip.Width;
            Content = root;
            ApplyTokens();
        }

        protected override void Open()
        {
            ApplyTokens();
            base.Open();
        }

        protected internal override void OnThemeChanged()
        {
            ApplyTokens();
            base.OnThemeChanged();
        }

        private void ApplyTokens()
        {
            var tokens = ThemeManager.Current;
            var insets = new Padding(tokens.SpacingSm);
            ContentInsets = insets;
            _root.Width = RichTooltip.Width - insets.Horizontal;
            _title.FontWeight = tokens.FontWeightBold;
        }
    }
}

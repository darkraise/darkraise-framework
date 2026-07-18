namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A small, right-aligned adornment painted at a tree node's trailing edge: a status badge,
/// a glyph, or muted secondary text. The tree paints these theme-consistently; on row hover
/// the node's <see cref="TreeNode.Actions"/> are shown instead.
/// </summary>
public readonly struct TreeDecoration
{
    public TreeDecorationKind Kind { get; init; }

    /// <summary>Content for <see cref="TreeDecorationKind.Badge"/> and <see cref="TreeDecorationKind.Text"/>.</summary>
    public string? Text { get; init; }

    /// <summary>Content for <see cref="TreeDecorationKind.Glyph"/>.</summary>
    public IconKind? Glyph { get; init; }

    /// <summary>Colour family for a badge; ignored for glyph/text unless <see cref="Color"/> is unset.</summary>
    public SemanticVariant Variant { get; init; }

    /// <summary>Explicit colour override for a glyph or text decoration.</summary>
    public Color? Color { get; init; }

    /// <summary>
    /// Trailing column this decoration occupies when the tree's
    /// <see cref="TreeView.AlignTrailingColumns"/> is on. Ascending index runs left-to-right
    /// within the right-anchored trailing block (column 0 is left-most). Ignored when alignment
    /// is off. Default 0.
    /// </summary>
    public int Column { get; init; }

    /// <summary>A filled, rounded badge with short text (e.g. a git status letter "M").</summary>
    public static TreeDecoration Badge(string text, SemanticVariant variant = SemanticVariant.Default, int column = 0) =>
        new()
        {
            Kind = TreeDecorationKind.Badge,
            Text = text,
            Variant = variant,
            Column = column,
        };

    /// <summary>A small stroked icon glyph, optionally tinted.</summary>
    public static TreeDecoration GlyphIcon(IconKind glyph, Color? color = null, int column = 0) =>
        new()
        {
            Kind = TreeDecorationKind.Glyph,
            Glyph = glyph,
            Color = color,
            Column = column,
        };

    /// <summary>Muted secondary text (e.g. a child count).</summary>
    public static TreeDecoration Muted(string text, int column = 0) =>
        new()
        {
            Kind = TreeDecorationKind.Text,
            Text = text,
            Column = column,
        };
}

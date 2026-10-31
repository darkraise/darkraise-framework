using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>What a control's editor tooltip says; a rich tooltip's own <c>Text</c> is null, so this is how it reads back.</summary>
internal sealed record EditorTooltip(Tooltip Tooltip, string Title, string? Chord, string? Description, bool HasIllustration)
{
    /// <summary>The title with the chord appended, as a plain tooltip would say it.</summary>
    public string PlainText => EditorTooltips.Plain(Title, Chord);
}

/// <summary>
/// The editor's tooltips (spec §8.2). Rail tools, panel footer buttons, strip toggles and the zoom capsule get a
/// <see cref="RichTooltip"/>: a title, the chord chip, one line of description, and for the retouch tools a small
/// drawing of what they do. Every other button keeps a plain tooltip with the chord appended (<see cref="Plain"/>).
/// </summary>
internal static class EditorTooltips
{
    private static readonly ConditionalWeakTable<Control, EditorTooltip> Attached = new();

    /// <summary>A rail tool's tooltip: its name, its group's chord, what it does, and a drawing for the retouch tools.</summary>
    public static Tooltip Tool(Control target, ToolId tool, string? chord) =>
        Rich(target, ToolRailView.ToolNameFor(tool), chord, DescriptionFor(tool), IllustrationFor(tool));

    /// <summary>A command button's tooltip: the site's title, the command's default chord and its description.</summary>
    public static Tooltip Command(Control target, CommandId command, string title) =>
        Rich(target, title, ChordFor(command), DescriptionFor(command), IllustrationFor(command));

    /// <summary>A rich tooltip in the caller's own words, for a toggle that runs no command id.</summary>
    public static Tooltip Rich(Control target, string title, string? chord, string? description, Control? illustration = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(title);
        if (Attached.TryGetValue(target, out var previous) && ReferenceEquals(previous.Tooltip.Target, target))
            previous.Tooltip.Target = null;
        var tooltip = RichTooltip.Attach(target, title, chord, description, illustration);
        Attached.AddOrUpdate(target, new EditorTooltip(tooltip, title, chord, description, illustration is not null));
        return tooltip;
    }

    /// <summary>A plain tooltip's text: the title, with the chord in brackets when there is one.</summary>
    public static string Plain(string title, string? chord) => string.IsNullOrEmpty(chord) ? title : $"{title} ({chord})";

    /// <summary>The chord <paramref name="command"/> ships with, as text, or null when it ships none.</summary>
    public static string? ChordFor(CommandId command) =>
        ShortcutResolver.DefaultChordFor(command) is { } chord ? KeyChordText.Format(chord) : null;

    /// <summary>What <paramref name="target"/>'s editor tooltip says, or null when it has none.</summary>
    public static EditorTooltip? For(Control target) => Attached.TryGetValue(target, out var tip) ? tip : null;

    /// <summary>One line on what the tool does.</summary>
    public static string DescriptionFor(ToolId tool) =>
        tool switch
        {
            ToolId.Move => "Moves the selected layer, or the selected pixels.",
            ToolId.MarqueeRect => "Selects a rectangle. Shift adds to the selection, Alt subtracts.",
            ToolId.MarqueeRoundedRect => "Selects a rectangle with rounded corners. Shift adds to the selection, Alt subtracts.",
            ToolId.MarqueeEllipse => "Selects an ellipse. Shift adds to the selection, Alt subtracts.",
            ToolId.Lasso => "Selects a freehand area.",
            ToolId.PolygonLasso => "Selects an area with straight edges, one click per corner.",
            ToolId.Wand => "Selects similar colors around the click.",
            ToolId.Crop => "Trims the canvas to a frame; drag its edges to resize it.",
            ToolId.Brush => "Paints with the foreground color.",
            ToolId.Pencil => "Paints hard-edged pixels with the foreground color.",
            ToolId.Eraser => "Erases to transparency.",
            ToolId.Clone => "Paints pixels copied from another spot. Alt-click sets the source.",
            ToolId.SpotHeal => "Removes a spot by blending in what surrounds it.",
            ToolId.HealingBrush => "Paints from a source and blends it into the texture and light around it.",
            ToolId.Type => "Adds text.",
            ToolId.Gradient => "Fills with a blend from the foreground to the background color.",
            ToolId.PaintBucket => "Fills similar colors around the click.",
            ToolId.Eyedropper => "Picks a color from the picture.",
            ToolId.Shapes => "Draws rectangles, ellipses and other shapes.",
            ToolId.Hand => "Pans the view. Hold Space to pan with any tool.",
            ToolId.Zoom => "Zooms in where you click; Alt zooms out.",
            ToolId.Slice => "Draws and edits regions: drag to draw, click to select, drag a handle to resize.",
            _ => tool.ToString(),
        };

    /// <summary>One line on what the command does, for the commands the rich sites carry; null for the rest.</summary>
    public static string? DescriptionFor(CommandId command) =>
        command switch
        {
            CommandId.NewLayer => "Adds an empty layer above the selected one.",
            CommandId.AddLayerMaskRevealAll => "Adds a mask that shows the whole layer.",
            CommandId.GroupLayers => "Puts the selected layers in a group.",
            CommandId.DeleteLayer => "Deletes the selected layers.",
            CommandId.ClipToBelow => "Shows this layer only where the layer below has pixels.",
            CommandId.ZoomIn => "Zooms in one step.",
            CommandId.ZoomOut => "Zooms out one step.",
            CommandId.ZoomFit => "Fits the whole picture in the window.",
            CommandId.ZoomActual => "Shows one picture pixel per screen pixel.",
            CommandId.Fill => "Fills the selection with a color or a pattern.",
            CommandId.ContentAwareFill => "Fills the selection from what surrounds it.",
            CommandId.AddLayerMaskFromSelection => "Masks the layer to the selection.",
            CommandId.InvertSelection => "Selects everything that is not selected.",
            CommandId.Deselect => "Drops the selection.",
            CommandId.ToolQuickMask => "Paints the selection as a mask.",
            CommandId.EnterDevelop => "Develops the photograph: exposure, color and detail.",
            CommandId.ExitDevelop => "Goes back to editing layers.",
            CommandId.ResetDevelop => "Puts every develop setting back to its default.",
            CommandId.CommitDevelop => "Bakes the develop into the picture and goes back to editing.",
            CommandId.ToggleDevelopCompare => "Shows the photograph before the develop.",
            CommandId.ToggleClippingOverlay => "Marks clipped highlights in red and clipped shadows in blue.",
            _ => null,
        };

    private static RetouchIllustration? IllustrationFor(ToolId tool) =>
        tool switch
        {
            ToolId.Clone => new RetouchIllustration(RetouchDrawing.CloneStamp),
            ToolId.HealingBrush => new RetouchIllustration(RetouchDrawing.Healing),
            ToolId.SpotHeal => new RetouchIllustration(RetouchDrawing.SpotHealing),
            _ => null,
        };

    private static RetouchIllustration? IllustrationFor(CommandId command) =>
        command == CommandId.ContentAwareFill ? new RetouchIllustration(RetouchDrawing.ContentAwareFill) : null;
}

/// <summary>The retouch drawings a rich tooltip carries (spec §8.2).</summary>
internal enum RetouchDrawing
{
    CloneStamp,
    Healing,
    SpotHealing,
    ContentAwareFill,
}

/// <summary>
/// A small before-and-after drawing of what a retouch tool does: two wells showing the picture's texture as bands,
/// an arrow between them, and the tool's mark in each. Painted from theme tokens, so it reads in both themes and under
/// any surface palette.
/// </summary>
internal sealed class RetouchIllustration(RetouchDrawing drawing) : Control
{
    private const int DrawingWidth = EditorMetrics.RetouchDrawingWidth;
    private const int DrawingHeight = EditorMetrics.RetouchDrawingHeight;

    public RetouchDrawing Drawing { get; } = drawing;

    public override Size MeasureOverride(Size available) =>
        new(available.Width is > 0 and < DrawingWidth ? available.Width : DrawingWidth, DrawingHeight);

    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var tokens = Tokens;
        float gap = tokens.SpacingSm;
        float arrowSpace = 4 * gap;
        float width = (contentArea.Width - arrowSpace) / 2f;
        float height = contentArea.Height;
        float top = contentArea.Y;
        float before = contentArea.X;
        float after = before + width + arrowSpace;

        PaintWell(ctx, before, top, width, height, tokens);
        PaintWell(ctx, after, top, width, height, tokens);
        PaintArrow(ctx, before + width + gap, top + height / 2f, arrowSpace - 2 * gap, tokens.ForegroundMuted);

        var accent = tokens.Primary.Base;
        float cy = top + height / 2f;
        float spot = height / 4f;
        float ring = height / 2f;
        float leftX = width * 0.3f;
        float rightX = width * 0.7f;

        switch (Drawing)
        {
            case RetouchDrawing.CloneStamp:
                Dot(ctx, before + leftX, cy, spot, tokens.Foreground);
                Crosshair(ctx, before + leftX, cy, ring, accent);
                Dot(ctx, after + leftX, cy, spot, tokens.Foreground);
                Dot(ctx, after + rightX, cy, spot, tokens.Foreground);
                ctx.DrawEllipse(after + rightX - ring / 2f, cy - ring / 2f, ring, ring, accent, 1.5f);
                break;
            case RetouchDrawing.Healing:
                Dot(ctx, before + rightX, cy, spot, tokens.Foreground);
                Crosshair(ctx, before + leftX, cy, ring, accent);
                ctx.DrawEllipse(after + rightX - ring / 2f, cy - ring / 2f, ring, ring, tokens.BorderHover, 1f);
                break;
            case RetouchDrawing.SpotHealing:
                Dot(ctx, before + width / 2f, cy, spot, tokens.Foreground);
                ctx.DrawEllipse(before + width / 2f - ring / 2f, cy - ring / 2f, ring, ring, accent, 1.5f);
                break;
            case RetouchDrawing.ContentAwareFill:
                float boxWidth = width / 3f;
                float boxHeight = height / 2f;
                ctx.FillRoundedRect(
                    before + (width - boxWidth) / 2f,
                    cy - boxHeight / 2f,
                    boxWidth,
                    boxHeight,
                    tokens.RadiusSm,
                    tokens.ForegroundMuted
                );
                var dash = DashStyle.Dash(3f, 2f, 0f);
                ctx.DrawRectangle(
                    before + (width - boxWidth) / 2f - 3f,
                    cy - boxHeight / 2f - 3f,
                    boxWidth + 6f,
                    boxHeight + 6f,
                    accent,
                    1f,
                    in dash
                );
                ctx.DrawRectangle(
                    after + (width - boxWidth) / 2f - 3f,
                    cy - boxHeight / 2f - 3f,
                    boxWidth + 6f,
                    boxHeight + 6f,
                    accent,
                    1f,
                    in dash
                );
                break;
        }
    }

    // The well, with three bands across it standing in for the picture's texture.
    private static void PaintWell(IDrawingContext ctx, float x, float y, float width, float height, ThemeTokens tokens)
    {
        ctx.FillRectangle(x, y, width, height, tokens.Surface2);
        for (int band = 1; band <= 3; band++)
            ctx.FillRectangle(x, y + height * band / 4f - 1f, width, 2f, tokens.BorderSubtle);
    }

    private static void PaintArrow(IDrawingContext ctx, float x, float cy, float length, Color color)
    {
        ctx.DrawLine(x, cy, x + length, cy, color, 1.5f);
        ctx.DrawLine(x + length - 4f, cy - 4f, x + length, cy, color, 1.5f);
        ctx.DrawLine(x + length - 4f, cy + 4f, x + length, cy, color, 1.5f);
    }

    private static void Dot(IDrawingContext ctx, float cx, float cy, float diameter, Color color) =>
        ctx.FillEllipse(cx - diameter / 2f, cy - diameter / 2f, diameter, diameter, color);

    private static void Crosshair(IDrawingContext ctx, float cx, float cy, float diameter, Color color)
    {
        ctx.DrawEllipse(cx - diameter / 2f, cy - diameter / 2f, diameter, diameter, color, 1.5f);
        ctx.DrawLine(cx - diameter / 2f - 3f, cy, cx + diameter / 2f + 3f, cy, color, 1f);
        ctx.DrawLine(cx, cy - diameter / 2f - 3f, cx, cy + diameter / 2f + 3f, color, 1f);
    }
}

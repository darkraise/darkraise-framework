using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Controls;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The gradient strip's way into the stop editor: the gradient itself, painted left to right, where a button
/// named it. The strip has no tool colours to resolve the default foreground-to-background ramp from, so black
/// to white stands in for it until a gradient is authored.
/// </summary>
internal sealed class GradientSwatchButton : Control
{
    internal const string SwatchName = "edit-gradient";

    private const int SwatchWidth = 72;

    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba White = new(255, 255, 255, 255);

    private readonly GradientOptionsViewModel _gradient;

    public GradientSwatchButton(GradientOptionsViewModel gradient)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        _gradient = gradient;
        Name = SwatchName;
        Width = SwatchWidth;
        Height = ThemeManager.Current.ControlHeightSm;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    // The framework declares OnPaintContent protected internal, which an override may only narrow to protected
    // across an assembly boundary (CS0507), so it forwards to an internal twin a test can drive.
    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => PaintSwatch(ctx, contentArea);

    internal void PaintSwatch(IDrawingContext ctx, Rectangle contentArea)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        // Built once per paint rather than per column: BuildSpec allocates two arrays.
        var spec = _gradient.BuildSpec(Black, White);
        int span = Math.Max(contentArea.Width - 1, 1);
        for (int i = 0; i < contentArea.Width; i++)
        {
            double t = (double)i / span;
            var sample = GradientPreview.SampleAt(spec, _gradient.Reverse ? 1 - t : t);
            ctx.FillRectangle(
                contentArea.X + i,
                contentArea.Y,
                1,
                contentArea.Height,
                new Color(sample.R, sample.G, sample.B, sample.A)
            );
        }
        // The framework's focus ring belongs to the box-model path, which is internal to Win32UI, so keyboard focus
        // is shown here as the ring's inner stroke.
        if (IsFocusVisible)
            ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.BorderFocus, 2f);
        else
            ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.Border);
    }
}

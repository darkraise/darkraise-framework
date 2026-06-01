namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Image-cropping stub — placeholder for the web template's
/// <c>&lt;ImageCropper&gt;</c>. Renders a fixed-aspect crop frame over
/// a future image source.
/// </summary>
/// <remarks>
/// Real image cropping requires bitmap loading (no shared pipeline in
/// Win32UI yet), draggable corner / edge handles, and a transform
/// preview. This stub renders the visual scaffold (border-bounded
/// frame + corner-handle markers) so callers can integrate the layout
/// shape today; the cropping itself comes when bitmap loading lands.
/// </remarks>
public class ImageCropper : Control
{
    public ImageCropper()
    {
        UsesBoxModel = true;
    }

    public float AspectRatio { get; set; } = 1f;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.Surface2,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(0),
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Crop frame at the centre.
        int frameW = (int)(contentArea.Width * 0.8f);
        int frameH = (int)(frameW / AspectRatio);
        if (frameH > contentArea.Height * 0.8f)
        {
            frameH = (int)(contentArea.Height * 0.8f);
            frameW = (int)(frameH * AspectRatio);
        }
        int fx = contentArea.X + (contentArea.Width - frameW) / 2;
        int fy = contentArea.Y + (contentArea.Height - frameH) / 2;
        ctx.DrawRectangle(fx, fy, frameW, frameH, Tokens.Primary.Base, 2f);

        // Corner handles
        const int handle = 8;
        var hcolor = Tokens.Primary.Base;
        ctx.FillRectangle(fx - handle / 2, fy - handle / 2, handle, handle, hcolor);
        ctx.FillRectangle(fx + frameW - handle / 2, fy - handle / 2, handle, handle, hcolor);
        ctx.FillRectangle(fx - handle / 2, fy + frameH - handle / 2, handle, handle, hcolor);
        ctx.FillRectangle(fx + frameW - handle / 2, fy + frameH - handle / 2, handle, handle, hcolor);
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : 320, HasExplicitHeight ? Height : 240);
}

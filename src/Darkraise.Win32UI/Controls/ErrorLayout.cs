namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Centered error-state page — mirrors the web template's
/// <c>errors/error-layout</c>. Shows a status code, title, description,
/// and optional action slot. Common use: route fallback for 404 / 500 /
/// 403 errors.
/// </summary>
public class ErrorLayout : Panel
{
    public ErrorLayout()
    {
        Surface = SurfaceLevel.Base;
        Padding = new Padding(64);
        Layout = new StackLayout(Orientation.Vertical, 16) { Align = StackAlign.Center, Justify = StackJustify.Center };
    }

    public string StatusCode { get; set; } = "404";
    public string Title { get; set; } = "Page not found";
    public string Description { get; set; } = "We couldn't find the page you were looking for.";

    private Control? _action;
    public Control? Action
    {
        get => _action;
        set
        {
            if (_action is not null)
                Remove(_action);
            _action = value;
            if (value is not null)
                Add(value);
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // The status-code megafont reads as the visual anchor; title +
        // description sit beneath it.
        float midX = contentArea.X + contentArea.Width / 2f;
        float y = contentArea.Y + contentArea.Height / 2f - 80;

        ctx.DrawText(
            StatusCode,
            Tokens.FontFamily,
            80f,
            fontStyle: 1,
            Tokens.Primary.Base,
            contentArea.X,
            y - 80,
            contentArea.Width,
            90,
            hAlign: 1,
            vAlign: 1
        );

        ctx.DrawText(
            Title,
            Tokens.FontFamily,
            Tokens.FontSizeXl,
            fontStyle: 1,
            Tokens.Foreground,
            contentArea.X,
            y + 10,
            contentArea.Width,
            32,
            hAlign: 1,
            vAlign: 1
        );

        ctx.DrawText(
            Description,
            Tokens.FontFamily,
            Tokens.FontSizeMd,
            fontStyle: 0,
            Tokens.ForegroundMuted,
            contentArea.X,
            y + 50,
            contentArea.Width,
            24,
            hAlign: 1,
            vAlign: 1
        );
    }
}

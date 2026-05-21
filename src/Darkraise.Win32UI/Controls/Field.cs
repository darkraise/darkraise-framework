namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Form-field scaffold — mirrors the web template's <c>&lt;Field&gt;</c>.
/// Stacks an optional Label, the bound Input control, an optional Hint,
/// and an Error message in a single vertical column. Error renders in
/// the destructive accent and replaces Hint when set.
/// </summary>
public class Field : Panel
{
    public Field()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Vertical, 6);
    }

    public string Label { get; set; } = "";
    public string Hint { get; set; } = "";
    public string Error { get; set; } = "";
    public bool Required { get; set; }

    private Control? _input;
    public Control? Input
    {
        get => _input;
        set
        {
            // Label and Hint/Error render via OnPaintContent, not as child
            // controls — so the only child is the bound Input. Reserve top
            // and bottom strips for the painted label/hint and arrange the
            // input in the middle via padding.
            if (_input is not null) Remove(_input);
            _input = value;
            if (value is not null) Add(value);
            // Reserve vertical space for painted Label (top) and Hint/Error (bottom).
            int top = string.IsNullOrEmpty(Label) ? 0 : 22;
            int bottom = (string.IsNullOrEmpty(Hint) && string.IsNullOrEmpty(Error)) ? 0 : 20;
            Padding = new Padding(0, top, 0, bottom);
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // The body input is a child control; Label / Hint / Error are
        // painted in-line so consumers don't have to attach extra controls.
        float y = contentArea.Y;
        if (!string.IsNullOrEmpty(Label))
        {
            var labelText = Required ? Label + " *" : Label;
            ctx.DrawText(labelText, Tokens.FontFamily, Tokens.FontSizeSm, fontStyle: 1, Tokens.Foreground,
                contentArea.X, y, contentArea.Width, 18, hAlign: 0, vAlign: 1);
        }

        string footer = string.IsNullOrEmpty(Error) ? Hint : Error;
        if (!string.IsNullOrEmpty(footer))
        {
            var color = string.IsNullOrEmpty(Error) ? Tokens.ForegroundMuted : Tokens.Destructive.Base;
            float footerY = contentArea.Y + contentArea.Height - 16;
            ctx.DrawText(footer, Tokens.FontFamily, Tokens.FontSizeSm, fontStyle: 0, color,
                contentArea.X, footerY, contentArea.Width, 16, hAlign: 0, vAlign: 1);
        }
    }
}

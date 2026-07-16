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
        Padding = Padding.Zero;
        Layout = new StackLayout(Orientation.Vertical, Tokens.FormLabelGap);
    }

    private string _label = "";
    public string Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private string _hint = "";
    public string Hint
    {
        get => _hint;
        set
        {
            if (_hint == value)
                return;
            _hint = value;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private string _error = "";
    public string Error
    {
        get => _error;
        set
        {
            if (_error == value)
                return;
            _error = value;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private bool _required;
    public bool Required
    {
        get => _required;
        set
        {
            if (_required == value)
                return;
            _required = value;
            Invalidate();
        }
    }

    // Height of the painted label strip reserved above the input.
    private const int LabelStrip = 22;

    // Height of the painted hint/error strip reserved below the input.
    private const int FooterStrip = 20;

    private Control? _input;
    public Control? Input
    {
        get => _input;
        set
        {
            // Label and Hint/Error render via OnPaintContent, not as child
            // controls — so the only child is the bound Input. Reserve top
            // and bottom strips for the painted label/hint via padding, then
            // paint into those strips in OnPaintContent (which sits OUTSIDE
            // the padded content-box where the input child lives).
            if (_input is not null)
                Remove(_input);
            _input = value;
            if (value is not null)
                Add(value);
            UpdateReservedStrips();
        }
    }

    [ThemeExempt(
        "only the top/bottom strips are reserved for the painted label/footer — the zero horizontal insets are "
            + "an absence, not a spacing choice"
    )]
    private void UpdateReservedStrips()
    {
        int top = string.IsNullOrEmpty(Label) ? 0 : LabelStrip;
        int bottom = (string.IsNullOrEmpty(Hint) && string.IsNullOrEmpty(Error)) ? 0 : FooterStrip;
        var padding = new Padding(0, top, 0, bottom);
        if (Padding == padding)
            return;
        Padding = padding;
        RequestHostLayout();
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // contentArea is the padding-inset content-box — the same rectangle the
        // input child occupies. The label/footer live in the padding strips,
        // so paint ABOVE (negative offset) and BELOW the content-box, never on
        // top of the input.
        if (!string.IsNullOrEmpty(Label))
        {
            var labelText = Required ? Label + " *" : Label;
            float labelY = contentArea.Y - LabelStrip;
            ctx.DrawText(
                labelText,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 1,
                Tokens.Foreground,
                contentArea.X,
                labelY,
                contentArea.Width,
                18,
                hAlign: 0,
                vAlign: 1
            );
        }

        string footer = string.IsNullOrEmpty(Error) ? Hint : Error;
        if (!string.IsNullOrEmpty(footer))
        {
            var color = string.IsNullOrEmpty(Error) ? Tokens.ForegroundMuted : Tokens.Destructive.Base;
            float footerY = contentArea.Y + contentArea.Height + 2;
            ctx.DrawText(
                footer,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                color,
                contentArea.X,
                footerY,
                contentArea.Width,
                16,
                hAlign: 0,
                vAlign: 1
            );
        }
    }
}

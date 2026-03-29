namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class TextBox : Control
{
    public TextBox() { Cursor = CursorType.IBeam; Focusable = true; UsesBoxModel = true; }

    private IntPtr _editHandle;
    private IntPtr _backgroundBrush;
    private IntPtr _editFont;

    private string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            if (_editHandle != IntPtr.Zero)
                NativeMethods.SendMessageString(_editHandle, NativeConstants.WM_SETTEXT, IntPtr.Zero, value);
            Invalidate();
        }
    }

    public string Placeholder { get; set; } = "";
    public int MaxLength { get; set; }
    public bool IsReadOnly { get; set; }
    public bool IsPassword { get; set; }
    public bool HasError { get; set; }

    public event Action<string>? TextChanged;

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        CreateEditControl();
    }

    protected override void OnHandleDestroyed()
    {
        DestroyEditResources();
        base.OnHandleDestroyed();
    }

    private void CreateEditControl()
    {
        var hPadding = Tokens.SpacingSm;
        var vPadding = Tokens.SpacingXs;
        var borderWidth = 1;

        uint editStyle = NativeConstants.WS_CHILD | NativeConstants.WS_VISIBLE
                         | NativeConstants.ES_AUTOHSCROLL | NativeConstants.ES_LEFT;
        if (IsPassword) editStyle |= NativeConstants.ES_PASSWORD;
        if (IsReadOnly) editStyle |= NativeConstants.ES_READONLY;

        var innerX = borderWidth + hPadding;
        var innerY = borderWidth + vPadding;
        var innerW = Width > 0 ? Width - 2 * innerX : 100;
        var innerH = Height > 0 ? Height - 2 * innerY : 20;

        _editHandle = NativeMethods.CreateWindowExW(
            0,
            "EDIT",
            _text,
            editStyle,
            innerX, innerY,
            innerW, innerH,
            Handle,
            IntPtr.Zero,
            NativeMethods.GetModuleHandle(null),
            IntPtr.Zero);

        if (_editHandle == IntPtr.Zero) return;

        if (MaxLength > 0)
            NativeMethods.SendMessage(_editHandle, NativeConstants.EM_SETLIMITTEXT, (IntPtr)MaxLength, IntPtr.Zero);

        UpdateEditFont();
    }

    private void UpdateEditFont()
    {
        if (_editHandle == IntPtr.Zero) return;

        FreeEditFont();

        var fontSize = Tokens.FontSizeMd;
        var weight = Tokens.FontWeightNormal;

        _editFont = NativeMethods.CreateFontW(
            -(int)fontSize, 0, 0, 0, weight, 0, 0, 0,
            NativeConstants.DEFAULT_CHARSET,
            0, 0, NativeConstants.CLEARTYPE_QUALITY, 0,
            Tokens.FontFamily);

        NativeMethods.SendMessage(_editHandle, NativeConstants.WM_SETFONT, _editFont, (IntPtr)1);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_CTLCOLOREDIT:
            {
                var hdc = wParam;
                var bg = Tokens.Background;
                var fg = Tokens.Foreground;
                NativeMethods.SetTextColor(hdc, (uint)fg.ToColorRef());
                NativeMethods.SetBkColor(hdc, (uint)bg.ToColorRef());

                if (_backgroundBrush != IntPtr.Zero)
                    NativeMethods.DeleteObject(_backgroundBrush);
                _backgroundBrush = NativeMethods.CreateSolidBrush((uint)bg.ToColorRef());
                return _backgroundBrush;
            }
            case NativeConstants.WM_COMMAND when HighWord(wParam) == NativeConstants.EN_CHANGE:
            {
                SyncTextFromEdit();
                return IntPtr.Zero;
            }
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    private void SyncTextFromEdit()
    {
        if (_editHandle == IntPtr.Zero) return;

        var len = (int)NativeMethods.SendMessage(
            _editHandle, NativeConstants.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero);

        if (len == 0)
        {
            _text = "";
            TextChanged?.Invoke(_text);
            Invalidate();
            return;
        }

        unsafe
        {
            var buffer = stackalloc char[len + 1];
            NativeMethods.SendMessage(
                _editHandle, NativeConstants.WM_GETTEXT, (IntPtr)(len + 1), (IntPtr)buffer);
            _text = new string(buffer, 0, len);
        }

        TextChanged?.Invoke(_text);
        Invalidate();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor = HasError ? Tokens.Destructive.Base
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Background,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // The native EDIT child renders actual text; only paint placeholder here.
        if (string.IsNullOrEmpty(_text) && !IsFocused && !string.IsNullOrEmpty(Placeholder))
        {
            var padding = Tokens.SpacingSm + 1;
            Renderer.DrawText(ctx, Placeholder, Tokens.ForegroundSubtle,
                contentArea.X + padding, contentArea.Y,
                contentArea.Width - padding * 2, contentArea.Height,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: TextBox is always in HWND mode (hosts native EDIT), so this
        // is the primary paint path. Replicate the 7-step chrome manually.
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
        else if (style.BorderColor.HasValue)
            e.Context.DrawRoundedRect(0, 0, w, h, style.Radius.Uniform, style.BorderColor.Value);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));

        if (style.FocusRing is { } ring)
            e.Context.DrawRoundedRect(-ring.Offset, -ring.Offset,
                w + ring.Offset * 2, h + ring.Offset * 2,
                style.Radius.Uniform + ring.Offset, ring.Color, ring.Width);
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        if (_editHandle != IntPtr.Zero)
        {
            var padding = Tokens.SpacingSm;
            var border = 1;
            var innerX = border + padding;
            var innerY = border + padding;
            NativeMethods.MoveWindow(_editHandle,
                innerX, innerY,
                Width - 2 * innerX,
                Height - 2 * innerY, true);
        }
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        if (_editHandle != IntPtr.Zero)
            NativeMethods.SetFocus(_editHandle);
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }

    public override Size MeasureOverride(Size available)
    {
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var w = Width > 0 ? Width : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();

        if (_backgroundBrush != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_backgroundBrush);
            _backgroundBrush = IntPtr.Zero;
        }

        UpdateEditFont();

        if (_editHandle != IntPtr.Zero)
            NativeMethods.InvalidateRect(_editHandle, IntPtr.Zero, true);
    }

    private void FreeEditFont()
    {
        if (_editFont != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_editFont);
            _editFont = IntPtr.Zero;
        }
    }

    private void DestroyEditResources()
    {
        if (_backgroundBrush != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_backgroundBrush);
            _backgroundBrush = IntPtr.Zero;
        }

        FreeEditFont();
        _editHandle = IntPtr.Zero;
    }

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}

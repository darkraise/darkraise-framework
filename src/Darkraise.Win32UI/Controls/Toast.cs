namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public enum ToastType
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>
/// Non-modal, auto-dismissing notification popup. Displays in the top-right corner of the screen.
/// </summary>
public class Toast : Control
{
    private static readonly List<Toast> _activeToasts = [];
    private const int ToastWidth = 320;
    private const int ToastHeight = 60;
    private const int ToastMargin = 8;
    private const int ScreenPadding = 16;
    private static readonly IntPtr DismissTimerId = 1;

    public string Message { get; set; } = "";
    public ToastType Type { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(3);

    // Like Popover/Window, a top-level popup HWND must own its D2D render target
    // and drive its own WM_PAINT — there is no parent surface to paint into.
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;

    /// <summary>
    /// Show a toast notification at the top-right of the screen.
    /// </summary>
    public static void Show(string message, ToastType type = ToastType.Info, TimeSpan? duration = null)
    {
        var toast = new Toast
        {
            Message = message,
            Type = type,
            Duration = duration ?? TimeSpan.FromSeconds(3),
            Width = ToastWidth,
            Height = ToastHeight,
        };

        _activeToasts.Add(toast);
        PositionToasts();
        toast.ShowPopup();
    }

    public Toast()
    {
        UsesBoxModel = true;
    }

    protected override string GetWindowClassName() => "DarkraiseToast";

    protected override uint GetWindowStyle() => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPSIBLINGS;

    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

    // ── Box model ──

    // A drop shadow drawn here would extend outside the popup HWND and be
    // clipped away — overlay windows get their shadow from the OS (DWM rounded
    // corners, applied in ShowPopup) instead of a box-model shadow.
    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceRaised,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
        };

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var tokens = Tokens;
        var (accentColor, iconKind) = Type switch
        {
            ToastType.Success => (tokens.Success.Base, IconKind.CircleCheck),
            ToastType.Warning => (tokens.Warning.Base, IconKind.TriangleAlert),
            ToastType.Error => (tokens.Destructive.Base, IconKind.CircleX),
            _ => (tokens.Primary.Base, IconKind.Info),
        };

        float w = contentArea.Width;
        float h = contentArea.Height;

        // Left accent stripe
        ctx.FillRoundedRectSides(0, 0, 4, h, 2, accentColor, roundLeft: true, roundRight: false);

        // Icon
        DrawIcon(ctx, iconKind, accentColor, 16, h);

        // Message text
        Renderer.DrawText(
            ctx,
            Message,
            tokens.Foreground,
            44,
            0,
            (int)(w - 52),
            (int)h,
            tokens.FontSizeMd,
            tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1
        );
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_PAINT:
                HandlePaint();
                return IntPtr.Zero;

            case NativeConstants.WM_ERASEBKGND:
                return (IntPtr)1;

            case NativeConstants.WM_TIMER when wParam == DismissTimerId:
                Dismiss();
                return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    private void HandlePaint()
    {
        NativeMethods.BeginPaint(Handle, out var ps);
        NativeMethods.GetClientRect(Handle, out var clientRect);
        int w = clientRect.Width,
            h = clientRect.Height;

        if (w > 0 && h > 0 && _d2dManager is not null && _d2dManager.IsCreated && _d2dContext is not null)
        {
            var rt = _d2dManager.RenderTarget;
            rt.BeginDraw();

            var bgColor = D2D1_COLOR_F.FromColor(Tokens.SurfaceRaised);
            unsafe
            {
                rt.Clear((IntPtr)(&bgColor));
            }

            _d2dContext.BeginFrame();
            VisualTreeRenderer.Render(this, _d2dContext, w, h);

            int hr = rt.EndDraw(out _, out _);
            if (_d2dManager.CheckDeviceLost(hr))
            {
                _d2dContext.Dispose();
                _d2dManager.Recreate();
                _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);
                NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
            }
        }

        NativeMethods.EndPaint(Handle, in ps);
    }

    private void ShowPopup()
    {
        CreateHandle(IntPtr.Zero);

        // DWM rounded corners give the popup its drop shadow (a box-model shadow
        // would be clipped by the window bounds) and match the Popover chrome.
        int cornerPref = NativeConstants.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        _d2dManager = new D2DRenderTargetManager(Handle);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);

        // Start auto-dismiss timer
        NativeMethods.SetTimer(Handle, DismissTimerId, (uint)Duration.TotalMilliseconds, IntPtr.Zero);
    }

    private void Dismiss()
    {
        NativeMethods.KillTimer(Handle, DismissTimerId);

        _d2dContext?.Dispose();
        _d2dContext = null;
        _d2dManager?.Dispose();
        _d2dManager = null;

        DestroyHandle();
        _activeToasts.Remove(this);
        PositionToasts();
    }

    private void DrawIcon(IDrawingContext ctx, IconKind kind, Color color, float iconPx, float containerH)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        float x = 16f;
        float y = (containerH - iconPx) / 2f;
        float scale = iconPx / 24f;

        var state = ctx.SaveState();
        ctx.Translate(x, y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, 2f, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    private static void PositionToasts()
    {
        int screenW = NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSCREEN);
        int yOffset = ScreenPadding;

        foreach (var toast in _activeToasts)
        {
            int x = screenW - ToastWidth - ScreenPadding;
            int y = yOffset;

            if (toast.Handle != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    toast.Handle,
                    IntPtr.Zero,
                    x,
                    y,
                    0,
                    0,
                    NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
                );
            }
            else
            {
                toast.X = x;
                toast.Y = y;
            }

            yOffset += ToastHeight + ToastMargin;
        }
    }

    public override Size MeasureOverride(Size available) => new(ToastWidth, ToastHeight);
}

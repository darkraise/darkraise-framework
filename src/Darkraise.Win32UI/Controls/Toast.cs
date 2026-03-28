namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public enum ToastType { Info, Success, Warning, Error }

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

    protected override string GetWindowClassName() => "DarkraiseToast";
    protected override uint GetWindowStyle() => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPSIBLINGS;
    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

    protected override void OnPaint(PaintEventArgs e)
    {
        var tokens = Tokens;
        var (accentColor, iconKind) = Type switch
        {
            ToastType.Success => (tokens.Success.Base, IconKind.CircleCheck),
            ToastType.Warning => (tokens.Warning.Base, IconKind.TriangleAlert),
            ToastType.Error => (tokens.Destructive.Base, IconKind.CircleX),
            _ => (tokens.Primary.Base, IconKind.Info),
        };

        float w = e.ClipBounds.Width;
        float h = e.ClipBounds.Height;
        float radius = tokens.RadiusMd;

        // Surface background
        GdiPlusRenderer.FillRoundedRect(e.Graphics, 0, 0, w, h, radius, tokens.Surface1);

        // Left accent stripe
        GdiPlusRenderer.FillRoundedRectSides(e.Graphics, 0, 0, 4, h, 2, accentColor, roundLeft: true, roundRight: false);

        // Border
        GdiPlusRenderer.DrawRoundedRect(e.Graphics, 0, 0, w, h, radius, tokens.Border);

        // Icon
        DrawIcon(e.Graphics, iconKind, accentColor, 16, h);

        // Message text
        Renderer.DrawText(e.Graphics, Message, tokens.Foreground,
            44, 0, w - 52, h,
            tokens.FontSizeMd, tokens.FontWeightNormal,
            hAlign: 0, vAlign: 1);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_TIMER && wParam == DismissTimerId)
        {
            Dismiss();
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    private void ShowPopup()
    {
        CreateHandle(IntPtr.Zero);

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);

        // Start auto-dismiss timer
        NativeMethods.SetTimer(Handle, DismissTimerId, (uint)Duration.TotalMilliseconds, IntPtr.Zero);
    }

    private void Dismiss()
    {
        NativeMethods.KillTimer(Handle, DismissTimerId);
        DestroyHandle();
        _activeToasts.Remove(this);
        PositionToasts();
    }

    private void DrawIcon(IntPtr graphics, IconKind kind, Color color, float iconPx, float containerH)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null) return;

        float x = 16f;
        float y = (containerH - iconPx) / 2f;
        float scale = iconPx / 24f;

        var state = GdiPlusRenderer.SaveState(graphics);
        NativeMethods.GdipTranslateWorldTransform(graphics, x, y, 0);
        NativeMethods.GdipScaleWorldTransform(graphics, scale, scale, 0);

        NativeMethods.GdipCreatePath(0, out var path);
        SvgPathParser.ParseToGdiPath(path, pathData);

        NativeMethods.GdipCreatePen1(color.ToArgb(), 2f / scale, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipSetPenLineCap197819(pen, NativeConstants.LineCapRound, NativeConstants.LineCapRound, NativeConstants.DashCapRound);
        NativeMethods.GdipSetPenLineJoin(pen, NativeConstants.LineJoinRound);
        NativeMethods.GdipDrawPath(graphics, pen, path);
        NativeMethods.GdipDeletePen(pen);
        NativeMethods.GdipDeletePath(path);

        GdiPlusRenderer.RestoreState(graphics, state);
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
                NativeMethods.SetWindowPos(toast.Handle, IntPtr.Zero, x, y, 0, 0,
                    NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE);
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

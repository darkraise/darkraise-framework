using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Darkraise.Win32UI.Automation.Os;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using AutomationUIElement = Darkraise.Win32UI.Automation.Elements.UIElement;

namespace Darkraise.AutomationHelper.Windows;

public partial class PickerOverlayWindow : Window
{
    const int GWL_EXSTYLE = -20;
    const uint WS_EX_TRANSPARENT = 0x00000020;
    const uint WS_EX_TOOLWINDOW = 0x00000080;

    [DllImport("user32.dll")]
    static extern nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    static extern nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    static extern nint WindowFromPoint(POINT point);

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X,
            Y;
    }

    OsdRect? _highlight;
    readonly DispatcherTimer _timer;
    nint _overlayHandle;
    nint _lastHighlightedHandle;
    double _dpiScaleX = 1.0;
    double _dpiScaleY = 1.0;
    bool _isFinalizingSelection;

    public PickerMode Mode { get; set; } = PickerMode.Window;

    public WindowHandle? PickedWindow { get; private set; }
    public AutomationUIElement? PickedElement { get; private set; }
    public AutoPoint PickedPoint { get; private set; }
    public uint? PickedArgb { get; private set; }
    public bool WasCancelled { get; private set; } = true;
    public static PickerOverlayWindow? ActiveInstance { get; private set; }

    public PickerOverlayWindow()
    {
        InitializeComponent();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += OnTimerTick;

        Loaded += OnLoaded;
        Closed += OnClosed;
        KeyDown += OnKeyDown;
        MouseDown += OnMouseDown;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        ActiveInstance = this;
        _overlayHandle = new WindowInteropHelper(this).Handle;
        var exStyle = (uint)(long)GetWindowLongPtrW(_overlayHandle, GWL_EXSTYLE);
        SetWindowLongPtrW(_overlayHandle, GWL_EXSTYLE, (nint)(exStyle | WS_EX_TOOLWINDOW));

        // Cache DPI scale for converting physical pixels to DIPs
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            _dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            _dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        _timer.Start();
    }

    void OnClosed(object? sender, EventArgs e)
    {
        if (ReferenceEquals(ActiveInstance, this))
            ActiveInstance = null;
    }

    void OnTimerTick(object? sender, EventArgs e)
    {
        if (!GetCursorPos(out var pt))
            return;

        // Temporarily make overlay transparent to hit-test
        SetTransparent(true);
        var hwnd = WindowFromPoint(pt);
        SetTransparent(false);

        // Skip our own window
        if (hwnd == _overlayHandle)
            return;

        if (Mode == PickerMode.Window)
        {
            var wnd = new WindowHandle(hwnd);
            if (wnd.IsChild)
                wnd = wnd.TopLevelWindow;

            if (wnd.Handle != _lastHighlightedHandle && wnd.IsAlive)
            {
                _lastHighlightedHandle = wnd.Handle;
                var rect = wnd.Rect;
                ShowHighlight(rect);
                UpdateInfo($"{wnd.ClassName}\n\"{TruncateText(wnd.Name, 40)}\"\n{wnd.ProgramName} ({wnd.ProcessId})", pt);
            }
        }
        else if (Mode == PickerMode.Element)
        {
            SetTransparent(true);
            var elm = AutomationUIElement.FromPoint(pt.X, pt.Y);
            SetTransparent(false);

            if (elm is not null)
            {
                var rect = elm.Rect;
                if (rect.Width > 0 && rect.Height > 0)
                {
                    ShowHighlight(rect);
                    UpdateInfo($"{elm.RoleText}\n\"{TruncateText(elm.Name, 40)}\"\n{rect.Width}x{rect.Height}", pt);
                }
                elm.Dispose();
            }
        }
        else if (Mode == PickerMode.Point)
        {
            UpdateInfo($"({pt.X}, {pt.Y})", pt);
        }
    }

    void ShowHighlight(AutoRect rect)
    {
        if (_highlight is null)
        {
            _highlight = OsdRect.Show(rect, 0x0000FF, 3);
        }
        else
        {
            _highlight.Update(rect);
        }
    }

    void UpdateInfo(string text, POINT physicalPt)
    {
        InfoBorder.Visibility = Visibility.Visible;
        InfoText.Text = text;
        // Convert physical screen pixels to DIPs for WPF margin
        InfoBorder.Margin = new Thickness(physicalPt.X / _dpiScaleX + 20, physicalPt.Y / _dpiScaleY + 20, 0, 0);
    }

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;
        SelectAtCursorAndClose();
    }

    public void ConfirmSelectionFromHotkey()
    {
        SelectAtCursorAndClose();
    }

    void SelectAtCursorAndClose()
    {
        if (_isFinalizingSelection)
            return;

        _isFinalizingSelection = true;
        _timer.Stop();
        GetCursorPos(out var pt);
        PickedPoint = new AutoPoint(pt.X, pt.Y);

        // Make transparent to get the real window/element under cursor
        SetTransparent(true);

        // Hide highlight so it doesn't interfere with capture
        _highlight?.Hide();

        if (Mode == PickerMode.Window)
        {
            var hwnd = WindowFromPoint(pt);
            var wnd = new WindowHandle(hwnd);
            if (wnd.IsChild)
                wnd = wnd.TopLevelWindow;
            PickedWindow = wnd;
        }
        else if (Mode == PickerMode.Element)
        {
            PickedElement = AutomationUIElement.FromPoint(pt.X, pt.Y);
            var hwnd = WindowFromPoint(pt);
            var wnd = new WindowHandle(hwnd);
            if (wnd.IsChild)
                wnd = wnd.TopLevelWindow;
            PickedWindow = wnd;
        }
        else if (Mode == PickerMode.Point)
        {
            // Hide overlay before capturing pixel color
            Opacity = 0;
            Thread.Sleep(50);

            var hwnd = WindowFromPoint(pt);
            PickedWindow = new WindowHandle(hwnd);
            PickedArgb = ScreenCapture.GetPixel(pt.X, pt.Y);
        }

        SetTransparent(false);

        WasCancelled = false;
        CloseOverlay();
    }

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            WasCancelled = true;
            _timer.Stop();
            CloseOverlay();
            return;
        }

        if (e.Key == Key.F3)
        {
            SelectAtCursorAndClose();
        }
    }

    void CloseOverlay()
    {
        _highlight?.Dispose();
        _highlight = null;
        Close();
    }

    void SetTransparent(bool transparent)
    {
        var exStyle = (uint)(long)GetWindowLongPtrW(_overlayHandle, GWL_EXSTYLE);
        if (transparent)
            SetWindowLongPtrW(_overlayHandle, GWL_EXSTYLE, (nint)(exStyle | WS_EX_TRANSPARENT));
        else
            SetWindowLongPtrW(_overlayHandle, GWL_EXSTYLE, (nint)(exStyle & ~WS_EX_TRANSPARENT));
    }

    static string TruncateText(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }
}

public enum PickerMode
{
    Window,
    Element,
    Point,
}

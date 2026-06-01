using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Darkraise.AutomationHelper.Commands;
using Darkraise.AutomationHelper.ViewModels;
using Darkraise.AutomationHelper.Windows;
using Darkraise.WpfEx;

namespace Darkraise.AutomationHelper.Views;

public partial class ShellView : Window
{
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(nint hWnd, int id);

    const int HotkeyId = 1;
    const uint VK_F3 = 0x72;
    const uint MOD_NOREPEAT = 0x4000;
    const int WM_HOTKEY = 0x0312;

    nint _hwnd;
    HwndSourceHook? _wndProcHook;

    public ShellView()
    {
        MaterialDesignWindowHelper.RegisterCommands(this);
        InitializeComponent();
        RegisterHotkeyCommands();
        PreviewKeyDown += OnPreviewKeyDown;
        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
    }

    // SourceInitialized fires right after the HWND is created — guaranteed to have a valid handle.
    void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd != 0)
        {
            try
            {
                if (RegisterHotKey(_hwnd, HotkeyId, MOD_NOREPEAT, VK_F3))
                {
                    _wndProcHook = WndProc;
                    HwndSource.FromHwnd(_hwnd)?.AddHook(_wndProcHook);
                }
            }
            catch
            { /* F3 may already be in use by another process */
            }
        }
    }

    nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && (int)wParam == HotkeyId)
        {
            handled = true;
            if (PickerOverlayWindow.ActiveInstance is { } activePicker)
            {
                activePicker.ConfirmSelectionFromHotkey();
                return 0;
            }

            Vm?.PerformF3Capture();
        }
        return 0;
    }

    void OnClosed(object? sender, EventArgs e)
    {
        if (_hwnd != 0)
        {
            UnregisterHotKey(_hwnd, HotkeyId);
            if (_wndProcHook is not null)
                HwndSource.FromHwnd(_hwnd)?.RemoveHook(_wndProcHook);
            _wndProcHook = null;
        }
    }

    void RegisterHotkeyCommands()
    {
        Bind(HotkeyCommands.CaptureFullScreen, _ => Vm?.ExecuteCaptureFullScreen());
        Bind(HotkeyCommands.CaptureRegion, _ => Vm?.ExecuteCaptureRegion());
        Bind(HotkeyCommands.HighlightElement, _ => Vm?.ExecuteHighlightElement());
        Bind(HotkeyCommands.Refresh, _ => Vm?.ExecuteRefresh());
        Bind(HotkeyCommands.CopyCode, _ => Vm?.ExecuteCopyCode());
        Bind(HotkeyCommands.SaveImage, _ => Vm?.ExecuteSaveImage());
        Bind(HotkeyCommands.CopyHex, _ => Vm?.ExecuteCopyHex());
        Bind(HotkeyCommands.TestFind, _ => Vm?.ExecuteTestFind());
    }

    // Fallback for F3 when the global hotkey registration fails
    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F3)
        {
            e.Handled = true;
            if (PickerOverlayWindow.ActiveInstance is { } activePicker)
            {
                activePicker.ConfirmSelectionFromHotkey();
                return;
            }

            Vm?.PerformF3Capture();
        }
    }

    void Bind(RoutedUICommand command, Action<object?> handler)
    {
        CommandBindings.Add(
            new CommandBinding(
                command,
                (_, e) =>
                {
                    handler(e.Parameter);
                    e.Handled = true;
                }
            )
        );
    }

    ShellViewModel? Vm => DataContext as ShellViewModel;
}

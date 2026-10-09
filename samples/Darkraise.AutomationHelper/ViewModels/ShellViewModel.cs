using System.Runtime.InteropServices;
using System.Windows;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.WpfEx;

namespace Darkraise.AutomationHelper.ViewModels;

[RootViewModel]
public class ShellViewModel : OneActiveConductor<DarkraiseScreen>
{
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

    public ShellViewModel()
    {
        DisplayName = "Automation Helper";

        Items.Add(new WindowFinderViewModel());
        Items.Add(new ElementInspectorViewModel());
        Items.Add(new ImageFinderViewModel());
        Items.Add(new ScreenCaptureViewModel());
        Items.Add(new ColorPickerViewModel());
        Items.Add(new InputRecorderViewModel());
    }

    protected override async Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        await base.OnInitializedAsync(cancellationToken);

        if (Items.Count > 0)
            await ActivateItemAsync(Items[0], cancellationToken);
    }

    // Capture at cursor position — called from ShellView (global hotkey + PreviewKeyDown fallback)
    public async void PerformF3Capture()
    {
        // Skip capture while Input Recorder is actively recording
        if (ActiveItem is InputRecorderViewModel { IsRecording: true })
            return;

        // Dismiss any active OSD highlight from previous TestFind/Highlight
        DismissAllHighlights();

        // Only minimize for ScreenCapture (needs clean screenshot) and ColorPicker (needs accurate pixel)
        bool needsMinimize = ActiveItem is ScreenCaptureViewModel or ColorPickerViewModel;

        if (needsMinimize)
        {
            MinimizeApp();
            await Task.Delay(300);
        }

        GetCursorPos(out var pt);
        var hwnd = WindowFromPoint(pt);
        var argb = ScreenCapture.GetPixel(pt.X, pt.Y);

        ApplyCapture(pt.X, pt.Y, hwnd, argb);

        if (needsMinimize)
            BringAppToFront();
    }

    void DismissAllHighlights()
    {
        foreach (var item in Items)
        {
            switch (item)
            {
                case ElementInspectorViewModel ei:
                    ei.DismissHighlight();
                    break;
                case WindowFinderViewModel wf:
                    wf.DismissHighlight();
                    break;
                case ImageFinderViewModel imf:
                    imf.DismissHighlight();
                    break;
            }
        }
    }

    void ApplyCapture(int x, int y, nint hwnd, uint argb)
    {
        switch (ActiveItem)
        {
            case WindowFinderViewModel vm:
            {
                var wnd = ResolveTopLevelWindow(hwnd);
                if (wnd.IsAlive)
                    vm.SelectWindowFromPoint(wnd);
                break;
            }
            case ElementInspectorViewModel vm:
            {
                var wnd = ResolveTopLevelWindow(hwnd);
                vm.SelectElementFromPoint(x, y, wnd);
                break;
            }
            case ScreenCaptureViewModel vm:
            {
                var wnd = ResolveTopLevelWindow(hwnd);
                if (wnd.IsAlive)
                    vm.CaptureWindowFromPoint(wnd);
                break;
            }
            case ColorPickerViewModel vm:
            {
                vm.SelectColorFromPoint(x, y, argb);
                break;
            }
            case ImageFinderViewModel vm:
            {
                var wnd = ResolveTopLevelWindow(hwnd);
                vm.SetTargetWindowFromPoint(wnd);
                break;
            }
        }
    }

    static WindowHandle ResolveTopLevelWindow(nint hwnd)
    {
        var wnd = new WindowHandle(hwnd);
        if (wnd.IsChild)
            wnd = wnd.TopLevelWindow;
        return wnd;
    }

    static void MinimizeApp()
    {
        var mainWindow = Application.Current.MainWindow;
        if (mainWindow is not null)
            mainWindow.WindowState = WindowState.Minimized;
    }

    static void BringAppToFront()
    {
        var mainWindow = Application.Current.MainWindow;
        if (mainWindow is null)
            return;

        mainWindow.WindowState = WindowState.Normal;
        mainWindow.Activate();
    }

    // In-app hotkeys (WPF command bindings, require app focus)

    public void ExecuteCaptureFullScreen()
    {
        if (GetItem<ScreenCaptureViewModel>() is { } vm)
        {
            _ = ActivateItemAsync(vm);
            vm.CaptureFullScreen();
        }
    }

    public void ExecuteCaptureRegion()
    {
        if (GetItem<ScreenCaptureViewModel>() is { } vm)
        {
            _ = ActivateItemAsync(vm);
            vm.CaptureRegion();
        }
    }

    public void ExecuteHighlightElement()
    {
        if (ActiveItem is ElementInspectorViewModel vm)
            vm.HighlightElement();
    }

    public void ExecuteRefresh()
    {
        switch (ActiveItem)
        {
            case WindowFinderViewModel wf:
                wf.RefreshWindows();
                break;
            case ElementInspectorViewModel ei:
                ei.RefreshElements();
                break;
        }
    }

    public void ExecuteCopyCode()
    {
        switch (ActiveItem)
        {
            case WindowFinderViewModel wf:
                wf.CopyCode();
                break;
            case ElementInspectorViewModel ei:
                ei.CopyCode();
                break;
            case ScreenCaptureViewModel sc:
                sc.CopyCode();
                break;
            case ColorPickerViewModel cp:
                cp.CopyCode();
                break;
            case ImageFinderViewModel imf:
                imf.CopyCode();
                break;
            case InputRecorderViewModel ir:
                ir.CopyCode();
                break;
        }
    }

    public void ExecuteTestFind()
    {
        switch (ActiveItem)
        {
            case WindowFinderViewModel wf:
                wf.TestFind();
                break;
            case ElementInspectorViewModel ei:
                ei.TestFind();
                break;
            case ImageFinderViewModel imf:
                imf.TestFind();
                break;
        }
    }

    public void ExecuteSaveImage()
    {
        if (ActiveItem is ScreenCaptureViewModel vm)
            vm.SaveImage();
    }

    public void ExecuteCopyHex()
    {
        if (ActiveItem is ColorPickerViewModel vm)
            vm.CopyHex();
    }

    T? GetItem<T>()
        where T : DarkraiseScreen
    {
        foreach (var item in Items)
        {
            if (item is T match)
                return match;
        }
        return null;
    }
}

using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Darkraise.AutomationHelper.Services;
using Darkraise.AutomationHelper.Windows;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Microsoft.Win32;

namespace Darkraise.AutomationHelper.ViewModels;

public class ScreenCaptureViewModel : DarkraiseScreen
{
    readonly CaptureService _captureService = new();
    BitmapSource? _capturedImage;
    string _captureInfo = "";
    string _generatedCode = "";
    AutoRect _lastCaptureRect;
    ImageData? _lastImageData;

    public ScreenCaptureViewModel()
    {
        DisplayName = "Screen Capture";

        CaptureFullScreenCommand = new RelayCommand(CaptureFullScreen);
        CaptureWindowCommand = new RelayCommand(CaptureWindow);
        CaptureRegionCommand = new RelayCommand(CaptureRegion);
        SaveImageCommand = new RelayCommand(SaveImage);
        CopyCodeCommand = new RelayCommand(CopyCode);
    }

    public ICommand CaptureFullScreenCommand { get; }
    public ICommand CaptureWindowCommand { get; }
    public ICommand CaptureRegionCommand { get; }
    public ICommand SaveImageCommand { get; }
    public ICommand CopyCodeCommand { get; }

    public BitmapSource? CapturedImage
    {
        get => _capturedImage;
        set
        {
            _capturedImage = value;
            NotifyOfPropertyChange();
        }
    }

    public string CaptureInfo
    {
        get => _captureInfo;
        set
        {
            _captureInfo = value;
            NotifyOfPropertyChange();
        }
    }

    public string GeneratedCode
    {
        get => _generatedCode;
        set
        {
            _generatedCode = value;
            NotifyOfPropertyChange();
        }
    }

    public void CaptureFullScreen()
    {
        // Small delay to let our window minimize
        var hwnd = GetOwnWindowHandle();
        MinimizeWindow(hwnd);
        Thread.Sleep(300);

        try
        {
            var imageData = _captureService.CaptureFullScreen();
            _lastImageData = imageData;
            _lastCaptureRect = AutoRect.FromXYWH(0, 0, imageData.Width, imageData.Height);
            CapturedImage = _captureService.ImageDataToBitmapSource(imageData);
            CaptureInfo = $"Full Screen: {imageData.Width} x {imageData.Height}";

            var codeGen = new CodeGenerator();
            GeneratedCode = codeGen.GenerateScreenCapture(_lastCaptureRect);
        }
        finally
        {
            RestoreWindow(hwnd);
        }
    }

    public void CaptureWindow()
    {
        var picker = new PickerOverlayWindow { Mode = PickerMode.Window };
        picker.ShowDialog();

        if (picker.WasCancelled || picker.PickedWindow is null)
            return;

        var window = picker.PickedWindow.Value;
        if (!window.IsAlive)
            return;

        var imageData = _captureService.CaptureWindow(window);
        _lastImageData = imageData;
        _lastCaptureRect = window.Rect;
        CapturedImage = _captureService.ImageDataToBitmapSource(imageData);
        CaptureInfo = $"Window: \"{TruncateText(window.Name, 30)}\" - {imageData.Width} x {imageData.Height}";

        var codeGen = new CodeGenerator();
        GeneratedCode = codeGen.GenerateWindowCapture(window);
    }

    public void CaptureWindowFromPoint(WindowHandle window)
    {
        if (!window.IsAlive)
            return;

        var imageData = _captureService.CaptureWindow(window);
        _lastImageData = imageData;
        _lastCaptureRect = window.Rect;
        CapturedImage = _captureService.ImageDataToBitmapSource(imageData);
        CaptureInfo = $"Window: \"{TruncateText(window.Name, 30)}\" - {imageData.Width} x {imageData.Height}";

        var codeGen = new CodeGenerator();
        GeneratedCode = codeGen.GenerateWindowCapture(window);
    }

    public void CaptureRegion()
    {
        var snapshot = _captureService.CaptureFullScreen();
        var picker = new RegionPickerWindow(snapshot);
        picker.ShowDialog();

        if (picker.WasCancelled || picker.SelectedRegion.Width <= 0 || picker.SelectedRegion.Height <= 0)
            return;

        var rect = picker.SelectedRegion;
        var imageData = _captureService.CaptureScreen(rect);
        _lastImageData = imageData;
        _lastCaptureRect = rect;
        CapturedImage = _captureService.ImageDataToBitmapSource(imageData);
        CaptureInfo = $"Region: ({rect.Left}, {rect.Top}) {rect.Width} x {rect.Height}";

        var codeGen = new CodeGenerator();
        GeneratedCode = codeGen.GenerateScreenCapture(rect);
    }

    public void SaveImage()
    {
        if (_lastImageData is null || _lastImageData.Width <= 0)
            return;

        var dialog = new SaveFileDialog
        {
            Filter = "PNG Image|*.png|BMP Image|*.bmp",
            DefaultExt = ".png",
            FileName = $"capture_{DateTime.Now:yyyyMMdd_HHmmss}",
        };

        if (dialog.ShowDialog() != true)
            return;

        var encoder = dialog.FilterIndex == 2 ? (BitmapEncoder)new BmpBitmapEncoder() : new PngBitmapEncoder();

        encoder.Frames.Add(BitmapFrame.Create(CapturedImage!));
        using var stream = System.IO.File.Create(dialog.FileName);
        encoder.Save(stream);
    }

    public void CopyCode()
    {
        if (!string.IsNullOrEmpty(GeneratedCode))
            Clipboard.SetText(GeneratedCode);
    }

    static nint GetOwnWindowHandle()
    {
        var mainWnd = Application.Current.MainWindow;
        return mainWnd is not null ? new System.Windows.Interop.WindowInteropHelper(mainWnd).Handle : 0;
    }

    static void MinimizeWindow(nint hwnd)
    {
        if (hwnd != 0)
            new WindowHandle(hwnd).Minimize();
    }

    static void RestoreWindow(nint hwnd)
    {
        if (hwnd != 0)
            new WindowHandle(hwnd).Restore();
    }

    static string TruncateText(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }
}

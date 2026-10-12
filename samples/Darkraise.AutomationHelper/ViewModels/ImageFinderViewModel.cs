using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Darkraise.AutomationHelper.Models;
using Darkraise.AutomationHelper.Services;
using Darkraise.AutomationHelper.Windows;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Automation.Os;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Microsoft.Win32;

namespace Darkraise.AutomationHelper.ViewModels;

public class ImageFinderViewModel : DarkraiseScreen
{
    readonly CaptureService _captureService = new();

    public static ImageAction[] ImageActions { get; } = (ImageAction[])Enum.GetValues(typeof(ImageAction));
    public static CaptureOptions[] CaptureFlagValues { get; } = (CaptureOptions[])Enum.GetValues(typeof(CaptureOptions));

    CapturedTemplate? _template;
    BitmapSource? _templatePreview;
    ImageAction _selectedAction = ImageAction.Find;
    WindowHandle _targetWindow;
    string _targetWindowInfo = "Full Screen";
    bool _useWindow;
    string _generatedCode = "";
    string _testResult = "";
    string _templateInfo = "";
    OsdRect? _highlight;

    public ImageFinderViewModel()
    {
        DisplayName = "Find Image";
        SearchConfig = new ImageSearchConfig();
        SearchConfig.Changed += UpdateGeneratedCode;

        CaptureRegionCommand = new RelayCommand(CaptureRegion);
        PickWindowCommand = new RelayCommand(PickWindow);
        LoadTemplateCommand = new RelayCommand(LoadTemplate);
        SaveTemplateCommand = new RelayCommand(SaveTemplate);
        TestFindCommand = new RelayCommand(TestFind);
        CopyCodeCommand = new RelayCommand(CopyCode);
    }

    public ICommand CaptureRegionCommand { get; }
    public ICommand PickWindowCommand { get; }
    public ICommand LoadTemplateCommand { get; }
    public ICommand SaveTemplateCommand { get; }
    public ICommand TestFindCommand { get; }
    public ICommand CopyCodeCommand { get; }

    public CapturedTemplate? Template
    {
        get => _template;
        private set
        {
            _template = value;
            TemplatePreview = value?.Preview;
            TemplateInfo = value is not null
                ? $"{value.DisplayInfo}{(value.FilePath is not null ? $"  |  {value.FilePath}" : "")}"
                : "";
            UpdateGeneratedCode();
        }
    }

    public BitmapSource? TemplatePreview
    {
        get => _templatePreview;
        set
        {
            _templatePreview = value;
            NotifyOfPropertyChange();
        }
    }

    public ImageSearchConfig SearchConfig { get; }

    public ImageAction SelectedAction
    {
        get => _selectedAction;
        set
        {
            _selectedAction = value;
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(IsWaitAction));
            UpdateGeneratedCode();
        }
    }

    public bool IsWaitAction => _selectedAction is ImageAction.Wait or ImageAction.WaitDisappear;

    public string TargetWindowInfo
    {
        get => _targetWindowInfo;
        set
        {
            _targetWindowInfo = value;
            NotifyOfPropertyChange();
        }
    }

    public bool UseWindow
    {
        get => _useWindow;
        set
        {
            _useWindow = value;
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(IsFullScreen));
            UpdateGeneratedCode();
        }
    }

    /// <summary>Inverse of UseWindow — bound to the "Full Screen" checkbox.</summary>
    public bool IsFullScreen
    {
        get => !_useWindow;
        set
        {
            _useWindow = !value;
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(UseWindow));
            UpdateGeneratedCode();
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

    public string TestResult
    {
        get => _testResult;
        set
        {
            _testResult = value;
            NotifyOfPropertyChange();
        }
    }

    public string TemplateInfo
    {
        get => _templateInfo;
        set
        {
            _templateInfo = value;
            NotifyOfPropertyChange();
        }
    }

    // --- Actions ---

    public void CaptureRegion()
    {
        var picker = new RegionPickerWindow();
        picker.ShowDialog();

        if (picker.WasCancelled || picker.SelectedRegion.Width <= 0 || picker.SelectedRegion.Height <= 0)
            return;

        var rect = picker.SelectedRegion;
        var imageData = ScreenCapture.CaptureScreen(rect);
        var preview = _captureService.ImageDataToBitmapSource(imageData);

        Template = new CapturedTemplate
        {
            ImageData = imageData,
            Preview = preview,
            CapturedRegion = rect,
        };
    }

    public void PickWindow()
    {
        var picker = new PickerOverlayWindow { Mode = PickerMode.Window };
        picker.ShowDialog();

        if (picker.WasCancelled || picker.PickedWindow is null)
            return;

        var wnd = picker.PickedWindow.Value;
        if (!wnd.IsAlive)
            return;

        _targetWindow = wnd;
        TargetWindowInfo = $"\"{TruncateText(wnd.Name, 40)}\" [{wnd.ClassName}]";
        UseWindow = true;
    }

    public void LoadTemplate()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Image Files|*.png;*.bmp|PNG Image|*.png|BMP Image|*.bmp",
            DefaultExt = ".png",
            Title = "Load Template Image",
        };

        if (dialog.ShowDialog() != true)
            return;

        var filePath = dialog.FileName;
        var imageData = ImageLoader.LoadFromFile(filePath);
        var preview = _captureService.ImageDataToBitmapSource(imageData);

        Template = new CapturedTemplate
        {
            ImageData = imageData,
            Preview = preview,
            FilePath = filePath,
        };
    }

    public void SaveTemplate()
    {
        if (_templatePreview is null)
            return;

        var dialog = new SaveFileDialog
        {
            Filter = "PNG Image|*.png|BMP Image|*.bmp",
            DefaultExt = ".png",
            FileName = $"template_{DateTime.Now:yyyyMMdd_HHmmss}",
        };

        if (dialog.ShowDialog() != true)
            return;

        var encoder = dialog.FilterIndex == 2 ? (BitmapEncoder)new BmpBitmapEncoder() : new PngBitmapEncoder();

        encoder.Frames.Add(BitmapFrame.Create(_templatePreview));
        using var stream = System.IO.File.Create(dialog.FileName);
        encoder.Save(stream);

        // Update the file path on the template so code gen reflects it
        if (_template is not null)
        {
            _template.FilePath = dialog.FileName;
            TemplateInfo = $"{_template.DisplayInfo}  |  {dialog.FileName}";
            UpdateGeneratedCode();
        }
    }

    protected override Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken = default)
    {
        if (close)
        {
            _highlight?.Dispose();
            _highlight = null;
        }
        return base.OnDeactivatedAsync(close, cancellationToken);
    }

    public void DismissHighlight()
    {
        _highlight?.Dispose();
        _highlight = null;
    }

    public void TestFind()
    {
        if (_template is null || _template.ImageData.Width <= 0)
        {
            TestResult = "No template loaded. Capture or load a template first.";
            return;
        }

        try
        {
            var subRect = SearchConfig.GetSubRect();
            var tolerance = SearchConfig.Tolerance;
            var options = SearchConfig.CaptureOptions;

            ImageMatch? match = null;

            if (_useWindow && _targetWindow.IsAlive)
            {
                match = ImageFinder.Find(_targetWindow, _template.ImageData, subRect, tolerance, options);
            }
            else
            {
                var area = ScreenInfo.Primary.Rect;
                match = ImageFinder.Find(area, _template.ImageData, tolerance);
            }

            if (match is not null)
            {
                TestResult = $"Found at ({match.X}, {match.Y})  size {match.Rect.Width}x{match.Rect.Height}";

                DismissHighlight();
                _highlight = OsdRect.Show(match.Rect, 0x00FF00, 3);
                _highlight.StartAnimation(0x00FF00, 0xFF0000, 250, 4);

                Task.Delay(TimeSpan.FromSeconds(2))
                    .ContinueWith(_ =>
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            _highlight?.Dispose();
                            _highlight = null;
                        });
                    });
            }
            else
            {
                TestResult = "Not found.";
            }
        }
        catch (Exception ex)
        {
            TestResult = $"Error: {ex.Message}";
        }
    }

    public void CopyCode()
    {
        if (!string.IsNullOrEmpty(GeneratedCode))
            Clipboard.SetText(GeneratedCode);
    }

    public void SetTargetWindowFromPoint(WindowHandle wnd)
    {
        if (!wnd.IsAlive)
            return;

        _targetWindow = wnd;
        TargetWindowInfo = $"\"{TruncateText(wnd.Name, 40)}\" [{wnd.ClassName}]";
        UseWindow = true;
    }

    public void UpdateGeneratedCode()
    {
        var sb = new StringBuilder();

        sb.AppendLine("using Darkraise.Win32UI.Automation.Screen;");
        sb.AppendLine("using Darkraise.Win32UI.Automation.Windows;");
        sb.AppendLine();

        // Template loading
        if (_template?.FilePath is not null)
            sb.AppendLine($"var template = ImageLoader.LoadFromFile(@\"{_template.FilePath}\");");
        else
            sb.AppendLine("var template = ImageLoader.LoadFromFile(\"TODO: save template and set path\");");

        // Window
        if (_useWindow && _targetWindow.IsAlive)
        {
            var escapedName = (_targetWindow.Name ?? "").Replace("\"", "\\\"");
            var escapedClass = (_targetWindow.ClassName ?? "").Replace("\"", "\\\"");
            sb.AppendLine($"var wnd = WindowHandle.Find(\"{escapedName}\", \"{escapedClass}\");");
        }

        sb.AppendLine();

        var tolerancePart = SearchConfig.Tolerance > 0 ? $", tolerance: {SearchConfig.Tolerance}" : "";
        var optionsPart =
            SearchConfig.CaptureOptions != CaptureOptions.Default
                ? $", options: CaptureOptions.{SearchConfig.CaptureOptions}"
                : "";
        var subRectPart = SearchConfig.UseSubRect
            ? $", subRect: AutoRect.FromXYWH({SearchConfig.SubRectLeft}, {SearchConfig.SubRectTop}, {SearchConfig.SubRectWidth}, {SearchConfig.SubRectHeight})"
            : "";
        var timeoutPart = $"{SearchConfig.WaitTimeout}";

        if (_useWindow && _targetWindow.IsAlive)
        {
            switch (_selectedAction)
            {
                case ImageAction.Find:
                    sb.AppendLine($"var match = ImageFinder.Find(wnd, template{subRectPart}{tolerancePart}{optionsPart});");
                    break;
                case ImageAction.MouseClick:
                    sb.AppendLine($"var match = ImageFinder.Find(wnd, template{subRectPart}{tolerancePart}{optionsPart});");
                    sb.AppendLine("match?.MouseClick();");
                    break;
                case ImageAction.MouseMove:
                    sb.AppendLine($"var match = ImageFinder.Find(wnd, template{subRectPart}{tolerancePart}{optionsPart});");
                    sb.AppendLine("match?.MouseMove();");
                    break;
                case ImageAction.MouseRightClick:
                    sb.AppendLine($"var match = ImageFinder.Find(wnd, template{subRectPart}{tolerancePart}{optionsPart});");
                    sb.AppendLine("match?.MouseRightClick();");
                    break;
                case ImageAction.FindAll:
                    sb.AppendLine($"var matches = ImageFinder.FindAll(wnd, template{subRectPart}{tolerancePart}{optionsPart});");
                    break;
                case ImageAction.Wait:
                    sb.AppendLine(
                        $"var match = ImageFinder.Wait({timeoutPart}, wnd, template{subRectPart}{tolerancePart}{optionsPart});"
                    );
                    break;
                case ImageAction.WaitDisappear:
                    sb.AppendLine(
                        $"ImageFinder.WaitDisappear({timeoutPart}, wnd, template{subRectPart}{tolerancePart}{optionsPart});"
                    );
                    break;
            }
        }
        else
        {
            // Full-screen overloads — subRect/options not supported on area overload
            var areaTolerancePart = SearchConfig.Tolerance > 0 ? $", {SearchConfig.Tolerance}" : "";
            switch (_selectedAction)
            {
                case ImageAction.Find:
                    sb.AppendLine($"var area = ScreenInfo.Primary.Rect;");
                    sb.AppendLine($"var match = ImageFinder.Find(area, template{areaTolerancePart});");
                    break;
                case ImageAction.MouseClick:
                    sb.AppendLine($"var area = ScreenInfo.Primary.Rect;");
                    sb.AppendLine($"var match = ImageFinder.Find(area, template{areaTolerancePart});");
                    sb.AppendLine("match?.MouseClick();");
                    break;
                case ImageAction.MouseMove:
                    sb.AppendLine($"var area = ScreenInfo.Primary.Rect;");
                    sb.AppendLine($"var match = ImageFinder.Find(area, template{areaTolerancePart});");
                    sb.AppendLine("match?.MouseMove();");
                    break;
                case ImageAction.MouseRightClick:
                    sb.AppendLine($"var area = ScreenInfo.Primary.Rect;");
                    sb.AppendLine($"var match = ImageFinder.Find(area, template{areaTolerancePart});");
                    sb.AppendLine("match?.MouseRightClick();");
                    break;
                case ImageAction.FindAll:
                    sb.AppendLine($"var area = ScreenInfo.Primary.Rect;");
                    sb.AppendLine($"var matches = ImageFinder.FindAll(area, template{areaTolerancePart});");
                    break;
                case ImageAction.Wait:
                    sb.AppendLine($"var area = ScreenInfo.Primary.Rect;");
                    sb.AppendLine($"var match = ImageFinder.Wait({timeoutPart}, area, template{areaTolerancePart});");
                    break;
                case ImageAction.WaitDisappear:
                    sb.AppendLine($"var area = ScreenInfo.Primary.Rect;");
                    sb.AppendLine($"ImageFinder.WaitDisappear({timeoutPart}, area, template{areaTolerancePart});");
                    break;
            }
        }

        GeneratedCode = sb.ToString().TrimEnd();
    }

    static string TruncateText(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }
}

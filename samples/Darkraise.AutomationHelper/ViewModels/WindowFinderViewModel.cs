using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Darkraise.AutomationHelper.Models;
using Darkraise.AutomationHelper.Services;
using Darkraise.AutomationHelper.Windows;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Automation.Os;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.AutomationHelper.ViewModels;

public class WindowFinderViewModel : DarkraiseScreen
{
    WindowTreeItem? _selectedWindow;
    string _generatedCode = "";
    FunctionFormat _selectedFormat = FunctionFormat.Find;
    bool _useControl;
    string _testResult = "";
    PickerOverlayWindow? _pickerWindow;
    OsdRect? _highlight;

    public WindowFinderViewModel()
    {
        DisplayName = "Find Window";

        SearchConfig = new WindowSearchConfig();
        SearchConfig.Changed += UpdateGeneratedCode;

        ControlConfig = new ControlSearchConfig();
        ControlConfig.Changed += UpdateGeneratedCode;

        PickWindowCommand = new RelayCommand(PickWindow);
        RefreshWindowsCommand = new RelayCommand(RefreshWindows);
        TestFindCommand = new RelayCommand(TestFind);
        CopyCodeCommand = new RelayCommand(CopyCode);
    }

    public ICommand PickWindowCommand { get; }
    public ICommand RefreshWindowsCommand { get; }
    public ICommand TestFindCommand { get; }
    public ICommand CopyCodeCommand { get; }

    public static FunctionFormat[] FunctionFormats { get; } = (FunctionFormat[])Enum.GetValues(typeof(FunctionFormat));

    public ObservableCollection<WindowTreeItem> WindowTree { get; } = [];
    public ObservableCollection<PropertyItem> WindowProperties { get; } = [];

    public WindowSearchConfig SearchConfig { get; }
    public ControlSearchConfig ControlConfig { get; }

    public WindowTreeItem? SelectedWindow
    {
        get => _selectedWindow;
        set
        {
            _selectedWindow = value;
            NotifyOfPropertyChange();
            if (value is not null)
                ShowWindowProperties(value);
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

    public FunctionFormat SelectedFormat
    {
        get => _selectedFormat;
        set
        {
            if (_selectedFormat == value)
                return;
            _selectedFormat = value;
            NotifyOfPropertyChange();
            UpdateGeneratedCode();
        }
    }

    public bool UseControl
    {
        get => _useControl;
        set
        {
            if (_useControl == value)
                return;
            _useControl = value;
            NotifyOfPropertyChange();
            UpdateGeneratedCode();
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

    public void PickWindow()
    {
        try
        {
            _pickerWindow = new PickerOverlayWindow { Mode = PickerMode.Window };
            _pickerWindow.ShowDialog();

            if ((_pickerWindow?.WasCancelled ?? false) || _pickerWindow?.PickedWindow is null)
                return;

            var window = _pickerWindow.PickedWindow.Value;
            if (!window.IsAlive)
                return;

            SearchConfig.PopulateFrom(window);

            WindowTree.Clear();
            var root = CreateTreeItem(window);
            PopulateChildren(root, window);
            WindowTree.Add(root);
            SelectedWindow = root;
        }
        finally
        {
            _pickerWindow?.Close();
            _pickerWindow = null;
        }
    }

    public void SelectWindowFromPoint(WindowHandle window)
    {
        try
        {
            if (!window.IsAlive)
                return;

            SearchConfig.PopulateFrom(window);

            WindowTree.Clear();
            var root = CreateTreeItem(window);
            PopulateChildren(root, window);
            WindowTree.Add(root);
            SelectedWindow = root;
        }
        finally
        {
            _pickerWindow?.Close();
            _pickerWindow = null;
        }
    }

    public void RefreshWindows()
    {
        WindowTree.Clear();
        var windows = WindowHandle.MainWindows;

        foreach (var wnd in windows)
        {
            var item = CreateTreeItem(wnd);
            WindowTree.Add(item);
        }
    }

    public void CopyCode()
    {
        if (!string.IsNullOrEmpty(GeneratedCode))
            Clipboard.SetText(GeneratedCode);
    }

    public void DismissHighlight()
    {
        _highlight?.Dispose();
        _highlight = null;
    }

    public void TestFind()
    {
        try
        {
            var name = SearchConfig.UseName && !string.IsNullOrEmpty(SearchConfig.Name) ? SearchConfig.Name : null;
            var className =
                SearchConfig.UseClassName && !string.IsNullOrEmpty(SearchConfig.ClassName) ? SearchConfig.ClassName : null;
            var programName =
                SearchConfig.UseProgramName && !string.IsNullOrEmpty(SearchConfig.ProgramName) ? SearchConfig.ProgramName : null;
            var flags = SearchConfig.FindHiddenToo ? FindWindowOptions.HiddenToo : FindWindowOptions.None;

            WindowHandle wnd;

            if (SelectedFormat == FunctionFormat.Wait)
            {
                try
                {
                    wnd = WindowHandle.Wait(SearchConfig.WaitTimeout, name, className, programName, flags);
                }
                catch (TimeoutException)
                {
                    TestResult = "Not found (timeout)";
                    return;
                }
            }
            else if (SelectedFormat == FunctionFormat.FindAll)
            {
                var all = WindowHandle.FindAll(name, className, programName, flags);
                if (all.Length == 0)
                {
                    TestResult = "Not found";
                    return;
                }

                wnd = all[0];
                TestResult = $"Found {all.Length} window(s): \"{wnd.Name}\" [{wnd.ClassName}]";

                var firstRect = wnd.Rect;
                if (firstRect.Width > 0 && firstRect.Height > 0)
                    ShowHighlight(firstRect);

                return;
            }
            else
            {
                wnd = WindowHandle.Find(name, className, programName, flags);
            }

            if (!wnd.IsAlive)
            {
                TestResult = "Not found";
                return;
            }

            TestResult = $"Found: \"{wnd.Name}\" [{wnd.ClassName}]";

            var rect = wnd.Rect;
            if (rect.Width > 0 && rect.Height > 0)
                ShowHighlight(rect);
        }
        catch (Exception ex)
        {
            TestResult = $"Error: {ex.Message}";
        }
    }

    void ShowHighlight(Darkraise.Win32UI.Automation.Types.AutoRect rect)
    {
        DismissHighlight();

        _highlight = OsdRect.Show(rect, 0x00FF00, 3);
        _highlight.StartAnimation(0x00FF00, 0x0000FF, 250, 4);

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

    public void UpdateGeneratedCode()
    {
        var codeGen = new CodeGenerator();
        GeneratedCode = codeGen.GenerateWindowCode(SearchConfig, UseControl ? ControlConfig : null, SelectedFormat);
    }

    void ShowWindowProperties(WindowTreeItem item)
    {
        WindowProperties.Clear();
        var wnd = item.Window;

        if (!wnd.IsAlive)
        {
            WindowProperties.Add(new PropertyItem("Status", "Window no longer exists"));
            return;
        }

        WindowProperties.Add(new PropertyItem("Handle", $"0x{wnd.Handle:X}"));
        WindowProperties.Add(new PropertyItem("Title", wnd.Name));
        WindowProperties.Add(new PropertyItem("ClassName", wnd.ClassName));
        WindowProperties.Add(new PropertyItem("ProgramName", wnd.ProgramName));
        WindowProperties.Add(new PropertyItem("ProgramPath", wnd.ProgramPath));
        WindowProperties.Add(new PropertyItem("ProcessId", wnd.ProcessId.ToString()));
        WindowProperties.Add(new PropertyItem("ThreadId", wnd.ThreadId.ToString()));

        var rect = wnd.Rect;
        WindowProperties.Add(new PropertyItem("Rect", $"{rect.Left}, {rect.Top}, {rect.Right}, {rect.Bottom}"));
        WindowProperties.Add(new PropertyItem("Size", $"{rect.Width} x {rect.Height}"));

        var clientRect = wnd.ClientRect;
        WindowProperties.Add(new PropertyItem("ClientSize", $"{clientRect.Width} x {clientRect.Height}"));

        WindowProperties.Add(new PropertyItem("IsVisible", wnd.IsVisible.ToString()));
        WindowProperties.Add(new PropertyItem("IsEnabled", wnd.IsEnabled.ToString()));
        WindowProperties.Add(new PropertyItem("IsMinimized", wnd.IsMinimized.ToString()));
        WindowProperties.Add(new PropertyItem("IsMaximized", wnd.IsMaximized.ToString()));
        WindowProperties.Add(new PropertyItem("IsTopMost", wnd.IsTopMost.ToString()));
        WindowProperties.Add(new PropertyItem("Style", $"0x{wnd.Style:X8}"));
        WindowProperties.Add(new PropertyItem("ExStyle", $"0x{wnd.ExStyle:X8}"));
        WindowProperties.Add(new PropertyItem("DPI", wnd.Dpi.ToString()));

        // Populate control config if this is a child window
        bool isRoot = WindowTree.Contains(item);
        if (!isRoot && wnd.IsChild)
        {
            ControlConfig.ClassName = wnd.ClassName;
            ControlConfig.Name = wnd.Name;
            ControlConfig.ControlId = wnd.ControlId != 0 ? wnd.ControlId : null;
            ControlConfig.UseClassName = !string.IsNullOrEmpty(wnd.ClassName);
            ControlConfig.UseName = !string.IsNullOrEmpty(wnd.Name);
            ControlConfig.UseControlId = wnd.ControlId != 0;
            UseControl = true;
        }

        UpdateGeneratedCode();
    }

    static WindowTreeItem CreateTreeItem(WindowHandle wnd)
    {
        return new WindowTreeItem
        {
            Window = wnd,
            Title = wnd.Name,
            ClassName = wnd.ClassName,
            ProgramName = wnd.ProgramName,
            ProcessId = wnd.ProcessId,
            IsVisible = wnd.IsVisible,
        };
    }

    static void PopulateChildren(WindowTreeItem parent, WindowHandle parentWnd, int depth = 0)
    {
        if (depth > 5)
            return; // Limit depth

        var children = parentWnd.Children;
        foreach (var childWnd in children)
        {
            var childItem = CreateTreeItem(childWnd);
            PopulateChildren(childItem, childWnd, depth + 1);
            parent.Children.Add(childItem);
        }
    }
}

public record PropertyItem(string Name, string Value);

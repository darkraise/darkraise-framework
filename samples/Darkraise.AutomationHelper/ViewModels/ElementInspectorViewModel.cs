using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Darkraise.AutomationHelper.Models;
using Darkraise.AutomationHelper.Services;
using Darkraise.AutomationHelper.Windows;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Os;
using Darkraise.Win32UI.Automation.Windows;
using AutomationUIElement = Darkraise.Win32UI.Automation.Elements.UIElement;

namespace Darkraise.AutomationHelper.ViewModels;

public class ElementInspectorViewModel : DarkraiseScreen
{
    ElementTreeItem? _selectedElement;
    string _generatedCode = "";
    string _windowInfo = "";
    string _testResult = "";
    string _actionValue = "";
    FunctionFormat _selectedFormat = FunctionFormat.Find;
    ElementAction _selectedAction = ElementAction.Find;
    WindowHandle _targetWindow;
    OsdRect? _highlight;

    public ElementInspectorViewModel()
    {
        DisplayName = "Find UI Element";

        SearchConfig = new ElementSearchConfig();
        SearchConfig.Changed += UpdateGeneratedCode;

        WindowConfig = new WindowSearchConfig();
        WindowConfig.Changed += UpdateGeneratedCode;

        PickWindowCommand = new RelayCommand(PickWindow);
        PickElementCommand = new RelayCommand(PickElement);
        RefreshElementsCommand = new RelayCommand(RefreshElements);
        HighlightElementCommand = new RelayCommand(HighlightElement);
        TestFindCommand = new RelayCommand(TestFind);
        CopyCodeCommand = new RelayCommand(CopyCode);
    }

    public ICommand PickWindowCommand { get; }
    public ICommand PickElementCommand { get; }
    public ICommand RefreshElementsCommand { get; }
    public ICommand HighlightElementCommand { get; }
    public ICommand TestFindCommand { get; }
    public ICommand CopyCodeCommand { get; }

    // --- Static collections for ComboBox binding ---

    public static ElementRole[] ElementRoles { get; } = (ElementRole[])Enum.GetValues(typeof(ElementRole));
    public static ElementAction[] ElementActions { get; } = (ElementAction[])Enum.GetValues(typeof(ElementAction));
    public static FunctionFormat[] FunctionFormats { get; } = (FunctionFormat[])Enum.GetValues(typeof(FunctionFormat));

    public bool IsSetValueAction => _selectedAction == ElementAction.SetValue;

    // --- Config models ---

    public ElementSearchConfig SearchConfig { get; }
    public WindowSearchConfig WindowConfig { get; }

    // --- Tree and properties ---

    public ObservableCollection<ElementTreeItem> ElementTree { get; } = [];
    public ObservableCollection<PropertyItem> ElementProperties { get; } = [];

    // --- Selected element ---

    public ElementTreeItem? SelectedElement
    {
        get => _selectedElement;
        set
        {
            _selectedElement = value;
            NotifyOfPropertyChange();
            if (value is not null)
                ShowElementProperties(value);
        }
    }

    // --- Bindable code and status ---

    public string GeneratedCode
    {
        get => _generatedCode;
        set
        {
            _generatedCode = value;
            NotifyOfPropertyChange();
        }
    }

    public string WindowInfo
    {
        get => _windowInfo;
        set
        {
            _windowInfo = value;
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

    public string ActionValue
    {
        get => _actionValue;
        set
        {
            _actionValue = value;
            NotifyOfPropertyChange();
            UpdateGeneratedCode();
        }
    }

    // --- Format / action selectors ---

    public FunctionFormat SelectedFormat
    {
        get => _selectedFormat;
        set
        {
            _selectedFormat = value;
            NotifyOfPropertyChange();
            UpdateGeneratedCode();
        }
    }

    public ElementAction SelectedAction
    {
        get => _selectedAction;
        set
        {
            _selectedAction = value;
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(IsSetValueAction));
            UpdateGeneratedCode();
        }
    }

    // --- Picker commands ---

    public void PickWindow()
    {
        var picker = new PickerOverlayWindow { Mode = PickerMode.Window };
        picker.ShowDialog();

        if (picker.WasCancelled || picker.PickedWindow is null)
            return;

        _targetWindow = picker.PickedWindow.Value;
        if (!_targetWindow.IsAlive)
            return;

        WindowConfig.PopulateFrom(_targetWindow);
        WindowInfo = $"\"{TruncateText(_targetWindow.Name, 40)}\" [{_targetWindow.ClassName}] - {_targetWindow.ProgramName}";
        LoadElementTree();
    }

    public void PickElement()
    {
        var picker = new PickerOverlayWindow { Mode = PickerMode.Element };
        picker.ShowDialog();

        if (picker.WasCancelled)
            return;

        if (picker.PickedWindow is not null)
        {
            _targetWindow = picker.PickedWindow.Value;
            WindowConfig.PopulateFrom(_targetWindow);
        }

        if (picker.PickedElement is not null)
        {
            var elm = picker.PickedElement;

            WindowInfo = _targetWindow.IsAlive ? $"\"{TruncateText(_targetWindow.Name, 40)}\" [{_targetWindow.ClassName}]" : "";

            SearchConfig.PopulateFrom(elm);

            ElementTree.Clear();
            var treeItem = CreateTreeItem(elm);
            ElementTree.Add(treeItem);
            SelectedElement = treeItem;

            // Also try loading full tree from window
            if (_targetWindow.IsAlive)
                LoadElementTree();
        }
    }

    public void SelectElementFromPoint(int x, int y, WindowHandle window)
    {
        if (window.IsAlive)
        {
            _targetWindow = window;
            WindowConfig.PopulateFrom(_targetWindow);
            WindowInfo = $"\"{TruncateText(_targetWindow.Name, 40)}\" [{_targetWindow.ClassName}]";
        }

        var elm = AutomationUIElement.FromPoint(x, y);
        if (elm is not null)
        {
            SearchConfig.PopulateFrom(elm);

            ElementTree.Clear();
            var treeItem = CreateTreeItem(elm);
            ElementTree.Add(treeItem);
            SelectedElement = treeItem;
            elm.Dispose();

            if (_targetWindow.IsAlive)
                LoadElementTree();
        }
    }

    // --- Tree operations ---

    public void RefreshElements()
    {
        if (_targetWindow.IsAlive)
            LoadElementTree();
    }

    // --- Highlight ---

    public void DismissHighlight()
    {
        _highlight?.Dispose();
        _highlight = null;
    }

    public void HighlightElement()
    {
        if (_selectedElement is null)
            return;

        var rect = _selectedElement.Rect;
        if (rect.Width > 0 && rect.Height > 0)
        {
            DismissHighlight();

            _highlight = OsdRect.Show(rect, 0x00FFFF, 3);
            _highlight.StartAnimation(0x00FFFF, 0xFF0000, 250, 4);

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
    }

    // --- Code generation ---

    public void CopyCode()
    {
        if (!string.IsNullOrEmpty(GeneratedCode))
            Clipboard.SetText(GeneratedCode);
    }

    void UpdateGeneratedCode()
    {
        var generator = Resolve<ICodeGenerator>();
        GeneratedCode = generator.GenerateElementCode(WindowConfig, SearchConfig, SelectedAction, SelectedFormat);
    }

    // --- Test find ---

    public void TestFind()
    {
        TestResult = "Searching...";

        try
        {
            if (!_targetWindow.IsAlive)
            {
                TestResult = "No target window selected.";
                return;
            }

            var finder = new UIElementFinder(_targetWindow);

            if (SearchConfig.UseRole && SearchConfig.Role.HasValue && SearchConfig.Role.Value != ElementRole.None)
                finder.WithRole(SearchConfig.Role.Value);

            if (SearchConfig.UseName && !string.IsNullOrEmpty(SearchConfig.Name))
                finder.WithName(SearchConfig.Name);

            if (SearchConfig.UseValue && !string.IsNullOrEmpty(SearchConfig.Value))
                finder.WithValue(SearchConfig.Value);

            if (SearchConfig.MaxDepth != 20)
                finder.MaxDepth(SearchConfig.MaxDepth);

            var elm = finder.Find();

            if (elm is null)
            {
                TestResult = "Element not found.";
                return;
            }

            // Highlight the found element
            var rect = elm.Rect;
            if (rect.Width > 0 && rect.Height > 0)
            {
                _highlight?.Dispose();
                _highlight = OsdRect.Show(rect, 0x00FF00, 3);
                _highlight.StartAnimation(0x00FF00, 0x00FFFF, 250, 4);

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

            // Execute action if not Find
            switch (SelectedAction)
            {
                case ElementAction.Invoke:
                    elm.Invoke();
                    break;
                case ElementAction.MouseClick:
                    elm.Click();
                    break;
                case ElementAction.MouseRightClick:
                    elm.RightClick();
                    break;
                case ElementAction.DoubleClick:
                    elm.DoubleClick();
                    break;
                case ElementAction.SetValue:
                    elm.SetValue(_actionValue);
                    break;
                case ElementAction.Focus:
                    elm.Focus();
                    break;
                case ElementAction.Select:
                    elm.Select();
                    break;
                case ElementAction.Expand:
                    elm.Expand();
                    break;
                case ElementAction.Collapse:
                    elm.Collapse();
                    break;
                case ElementAction.Toggle:
                    elm.Toggle();
                    break;
                case ElementAction.ScrollIntoView:
                    elm.ScrollIntoView();
                    break;
            }

            var actionSuffix = SelectedAction != ElementAction.Find ? $" | Action: {SelectedAction}" : "";

            TestResult = $"Found: {elm.RoleText} \"{TruncateText(elm.Name, 40)}\"{actionSuffix}";
            elm.Dispose();
        }
        catch (Exception ex)
        {
            TestResult = $"Error: {ex.Message}";
        }
    }

    // --- Private helpers ---

    void LoadElementTree()
    {
        ElementTree.Clear();

        var root = AutomationUIElement.FromWindow(_targetWindow);
        if (root is null)
            return;

        var rootItem = CreateTreeItem(root);
        LoadChildren(rootItem, root, 0);
        ElementTree.Add(rootItem);

        root.Dispose();
    }

    void LoadChildren(ElementTreeItem parent, AutomationUIElement parentElement, int depth)
    {
        if (depth > 8)
            return; // Limit depth to prevent hangs

        try
        {
            var children = parentElement.Children;
            foreach (var child in children)
            {
                var childItem = CreateTreeItem(child);
                LoadChildren(childItem, child, depth + 1);
                parent.Children.Add(childItem);
                child.Dispose();
            }
        }
        catch
        { /* Some elements may not support enumeration */
        }
    }

    void ShowElementProperties(ElementTreeItem item)
    {
        ElementProperties.Clear();

        ElementProperties.Add(new PropertyItem("Role", item.RoleText));
        ElementProperties.Add(new PropertyItem("Name", item.Name ?? "(none)"));
        ElementProperties.Add(new PropertyItem("Value", item.Value ?? "(none)"));
        ElementProperties.Add(new PropertyItem("Description", item.Description ?? "(none)"));
        ElementProperties.Add(new PropertyItem("State", item.State.ToString()));
        ElementProperties.Add(new PropertyItem("DefaultAction", item.DefaultAction ?? "(none)"));

        var rect = item.Rect;
        ElementProperties.Add(new PropertyItem("Rect", $"{rect.Left}, {rect.Top}, {rect.Right}, {rect.Bottom}"));
        ElementProperties.Add(new PropertyItem("Size", $"{rect.Width} x {rect.Height}"));
        ElementProperties.Add(new PropertyItem("ChildCount", item.Children.Count.ToString()));

        // Populate search config from selected element so code generation stays in sync
        SearchConfig.Role = item.Role;
        SearchConfig.Name = item.Name ?? "";
        SearchConfig.Value = item.Value ?? "";
        SearchConfig.Description = item.Description ?? "";
        SearchConfig.UseRole = item.Role != ElementRole.None;
        SearchConfig.UseName = !string.IsNullOrEmpty(item.Name);
        SearchConfig.UseValue = false;
        SearchConfig.UseDescription = !SearchConfig.UseName && !string.IsNullOrEmpty(item.Description);

        UpdateGeneratedCode();
    }

    static ElementTreeItem CreateTreeItem(AutomationUIElement element)
    {
        return new ElementTreeItem
        {
            Name = element.Name,
            Role = element.Role,
            RoleText = element.RoleText,
            Value = element.Value,
            Description = element.Description,
            State = element.State,
            DefaultAction = element.DefaultAction,
            Rect = element.Rect,
        };
    }

    static string TruncateText(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }

    protected override Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken)
    {
        if (close && _highlight is not null)
        {
            _highlight.Dispose();
            _highlight = null;
        }
        return base.OnDeactivatedAsync(close, cancellationToken);
    }
}

using System.Collections.ObjectModel;
using System.Windows.Input;
using Darkraise.Automation.Dialog;
using Darkraise.Automation.Os;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class DialogsMenusDemoViewModel : DarkraiseScreen
{
    // --- Message Dialogs ---
    private string _messageDialogResult = "";

    // --- Input Dialog ---
    private string _inputPrompt = "What is your name?";
    private string _inputTitle = "Input Demo";
    private string _inputDefault = "World";
    private string _inputResult = "";

    // --- File Dialogs ---
    private string _fileDialogResult = "";

    // --- Color & Font ---
    private string _colorResult = "";
    private string _fontResult = "";

    // --- Popup Menu ---
    private string _menuItemText = "Menu Item";
    private string _menuResult = "";

    // --- Tray Icon ---
    private string _trayTooltip = "Darkraise Demo";
    private bool _isTrayVisible;
    private string _trayStatus = "";

    private TrayIcon? _trayIcon;

    public DialogsMenusDemoViewModel()
    {
        DisplayName = "Dialogs & Menus";
    }

    // ========== Message Dialogs ==========

    public string MessageDialogResult
    {
        get => _messageDialogResult;
        set => Set(ref _messageDialogResult, value);
    }

    public ICommand ShowMessageCommand => new RelayCommand(() => ShowMessage(DialogIcon.None));
    public ICommand ShowErrorCommand => new RelayCommand(() => ShowMessage(DialogIcon.Error));
    public ICommand ShowWarningCommand => new RelayCommand(() => ShowMessage(DialogIcon.Warning));
    public ICommand ShowInfoCommand => new RelayCommand(() => ShowMessage(DialogIcon.Info));
    public ICommand ShowYesNoCommand => new RelayCommand(DoShowYesNo);

    private void ShowMessage(DialogIcon icon)
    {
        try
        {
            var result = icon switch
            {
                DialogIcon.Error => AutomationDialog.ShowError("This is an error message.", "Error Demo"),
                DialogIcon.Warning => AutomationDialog.ShowWarning("This is a warning message.", "Warning Demo"),
                DialogIcon.Info => AutomationDialog.ShowInfo("This is an info message.", "Info Demo"),
                _ => AutomationDialog.Show("This is a plain message.", "Message Demo")
            };
            MessageDialogResult = $"Result: {result}";
        }
        catch (Exception ex)
        {
            MessageDialogResult = $"Error: {ex.Message}";
        }
    }

    private void DoShowYesNo()
    {
        try
        {
            var result = AutomationDialog.ShowYesNo("Do you like this framework?", "Yes/No Demo");
            MessageDialogResult = $"ShowYesNo result: {result} ({(result ? "Yes" : "No")})";
        }
        catch (Exception ex)
        {
            MessageDialogResult = $"Error: {ex.Message}";
        }
    }

    // ========== Input Dialog ==========

    public string InputPrompt
    {
        get => _inputPrompt;
        set => Set(ref _inputPrompt, value);
    }

    public string InputTitle
    {
        get => _inputTitle;
        set => Set(ref _inputTitle, value);
    }

    public string InputDefault
    {
        get => _inputDefault;
        set => Set(ref _inputDefault, value);
    }

    public string InputResult
    {
        get => _inputResult;
        set => Set(ref _inputResult, value);
    }

    public ICommand ShowInputCommand => new RelayCommand(DoShowInput);

    private void DoShowInput()
    {
        try
        {
            var result = AutomationDialog.ShowInput(InputPrompt, InputTitle, InputDefault);
            InputResult = result is null ? "Cancelled" : $"Input: \"{result}\"";
        }
        catch (Exception ex)
        {
            InputResult = $"Error: {ex.Message}";
        }
    }

    // ========== File Dialogs ==========

    public string FileDialogResult
    {
        get => _fileDialogResult;
        set => Set(ref _fileDialogResult, value);
    }

    public ICommand ShowOpenFileCommand => new RelayCommand(DoShowOpenFile);
    public ICommand ShowSaveFileCommand => new RelayCommand(DoShowSaveFile);
    public ICommand ShowOpenFilesCommand => new RelayCommand(DoShowOpenFiles);
    public ICommand ShowSelectFolderCommand => new RelayCommand(DoShowSelectFolder);

    private void DoShowOpenFile()
    {
        try
        {
            var result = AutomationDialog.ShowOpenFile(
                "Open File Demo",
                "All Files (*.*)|*.*|Text Files (*.txt)|*.txt");
            FileDialogResult = result is null ? "Cancelled" : $"Selected: {result}";
        }
        catch (Exception ex)
        {
            FileDialogResult = $"Error: {ex.Message}";
        }
    }

    private void DoShowSaveFile()
    {
        try
        {
            var result = AutomationDialog.ShowSaveFile(
                "Save File Demo",
                "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                defaultFileName: "demo.txt");
            FileDialogResult = result is null ? "Cancelled" : $"Save to: {result}";
        }
        catch (Exception ex)
        {
            FileDialogResult = $"Error: {ex.Message}";
        }
    }

    private void DoShowOpenFiles()
    {
        try
        {
            var result = AutomationDialog.ShowOpenFiles(
                "Open Multiple Files Demo",
                "All Files (*.*)|*.*");
            if (result is null)
            {
                FileDialogResult = "Cancelled";
            }
            else
            {
                FileDialogResult = $"Selected {result.Length} file(s):\n" +
                                   string.Join("\n", result.Select(f => $"  {f}"));
            }
        }
        catch (Exception ex)
        {
            FileDialogResult = $"Error: {ex.Message}";
        }
    }

    private void DoShowSelectFolder()
    {
        try
        {
            var result = AutomationDialog.ShowSelectFolder("Select Folder Demo");
            FileDialogResult = result is null ? "Cancelled" : $"Folder: {result}";
        }
        catch (Exception ex)
        {
            FileDialogResult = $"Error: {ex.Message}";
        }
    }

    // ========== Color & Font ==========

    public string ColorResult
    {
        get => _colorResult;
        set => Set(ref _colorResult, value);
    }

    public string FontResult
    {
        get => _fontResult;
        set => Set(ref _fontResult, value);
    }

    public ICommand ShowColorPickerCommand => new RelayCommand(DoShowColorPicker);
    public ICommand ShowFontChooserCommand => new RelayCommand(DoShowFontChooser);

    private void DoShowColorPicker()
    {
        try
        {
            var result = AutomationDialog.ShowColorPicker();
            if (result is null)
            {
                ColorResult = "Cancelled";
            }
            else
            {
                var bgr = result.Value;
                var b = (bgr >> 16) & 0xFF;
                var g = (bgr >> 8) & 0xFF;
                var r = bgr & 0xFF;
                ColorResult = $"Color: #{r:X2}{g:X2}{b:X2} (BGR: 0x{bgr:X6})";
            }
        }
        catch (Exception ex)
        {
            ColorResult = $"Error: {ex.Message}";
        }
    }

    private void DoShowFontChooser()
    {
        try
        {
            var result = AutomationDialog.ShowFontChooser("Segoe UI", 14);
            if (result is null)
            {
                FontResult = "Cancelled";
            }
            else
            {
                FontResult = $"Font: {result.Name}, Size: {result.Size}\n" +
                             $"Bold: {result.Bold}, Italic: {result.Italic}\n" +
                             $"Color: 0x{result.Color:X6}";
            }
        }
        catch (Exception ex)
        {
            FontResult = $"Error: {ex.Message}";
        }
    }

    // ========== Popup Menu ==========

    public ObservableCollection<string> MenuItems { get; } = ["Open", "Save", "---", "Exit"];

    public string MenuItemText
    {
        get => _menuItemText;
        set => Set(ref _menuItemText, value);
    }

    public string MenuResult
    {
        get => _menuResult;
        set => Set(ref _menuResult, value);
    }

    public ICommand AddMenuItemCommand => new RelayCommand(DoAddMenuItem);
    public ICommand AddSeparatorCommand => new RelayCommand(() => MenuItems.Add("---"));
    public ICommand ClearMenuItemsCommand => new RelayCommand(() => MenuItems.Clear());
    public ICommand ShowMenuCommand => new RelayCommand(DoShowMenu);

    private void DoAddMenuItem()
    {
        if (!string.IsNullOrWhiteSpace(MenuItemText))
            MenuItems.Add(MenuItemText);
    }

    private void DoShowMenu()
    {
        if (MenuItems.Count == 0)
        {
            MenuResult = "No items to show.";
            return;
        }

        try
        {
            using var menu = new PopupMenu();
            var idMap = new Dictionary<int, string>();

            foreach (var item in MenuItems)
            {
                if (item == "---")
                {
                    menu.AddSeparator();
                }
                else
                {
                    var id = menu.Add(item);
                    idMap[id] = item;
                }
            }

            var selected = menu.Show();
            MenuResult = selected < 0
                ? "Cancelled (no selection)"
                : $"Selected: \"{idMap.GetValueOrDefault(selected, "?")}\" (ID: {selected})";
        }
        catch (Exception ex)
        {
            MenuResult = $"Error: {ex.Message}";
        }
    }

    // ========== Tray Icon ==========

    public string TrayTooltip
    {
        get => _trayTooltip;
        set => Set(ref _trayTooltip, value);
    }

    public bool IsTrayVisible
    {
        get => _isTrayVisible;
        set => Set(ref _isTrayVisible, value);
    }

    public string TrayStatus
    {
        get => _trayStatus;
        set => Set(ref _trayStatus, value);
    }

    public ObservableCollection<string> TrayEventLog { get; } = [];

    public ICommand ToggleTrayCommand => new RelayCommand(DoToggleTray);
    public ICommand ClearTrayLogCommand => new RelayCommand(() => TrayEventLog.Clear());

    private void DoToggleTray()
    {
        if (_trayIcon != null)
        {
            _trayIcon.Dispose();
            _trayIcon = null;
            IsTrayVisible = false;
            TrayStatus = "Tray icon hidden.";
            return;
        }

        try
        {
            _trayIcon = new TrayIcon
            {
                Tooltip = TrayTooltip,
                OnClick = () => System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    TrayEventLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Left click");
                }),
                OnDoubleClick = () => System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    TrayEventLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Double click");
                }),
                OnRightClick = () => System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    TrayEventLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Right click");
                })
            };
            _trayIcon.Show();
            IsTrayVisible = true;
            TrayStatus = $"Tray icon shown (tooltip: \"{TrayTooltip}\").";
        }
        catch (Exception ex)
        {
            TrayStatus = $"Error: {ex.Message}";
        }
    }

    // ========== Lifecycle ==========

    protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            _trayIcon?.Dispose();
            _trayIcon = null;
        }

        await base.OnDeactivateAsync(close, cancellationToken);
    }
}

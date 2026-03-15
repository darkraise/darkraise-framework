using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using Darkraise.Automation.Elements;
using Darkraise.Automation.Screen;
using Darkraise.Automation.Triggers;
using Darkraise.Automation.Windows;
using Darkraise.WpfEx;
using AutoClipboard = Darkraise.Automation.Input.Clipboard;
using AutoKeyboard = Darkraise.Automation.Input.Keyboard;
using AutoMouse = Darkraise.Automation.Input.Mouse;
using AutoModifierKeys = Darkraise.Automation.Input.ModifierKeys;
using KeyCode = Darkraise.Automation.Input.KeyCode;

namespace Darkraise.WpfDemo.ViewModels;

public class AutomationDemoViewModel : DarkraiseScreen
{
    // --- Window Explorer ---
    private string _windowSearchName = "";
    private WindowInfoItem? _selectedWindow;
    private string _windowDetails = "";

    // --- Mouse & Keyboard ---
    private string _mousePosition = "";
    private string _keyStates = "";
    private string _sendKeysText = "Ctrl+A";
    private string _typeText = "Hello World";
    private string _clipboardText = "";
    private bool _isTracking;

    // --- Screen & Display ---
    private string _screenInfoText = "";
    private string _pixelColor = "";

    // --- UI Element Inspector ---
    private string _elementInfo = "";
    private bool _isInspecting;

    // --- Triggers ---
    private string _hotkeyText = "Ctrl+F1";
    private string _autotextTriggerText = "btw";
    private string _autotextReplacementText = "by the way";
    private bool _isTriggersRunning;

    private DispatcherTimer? _trackingTimer;
    private TriggerManager? _triggerManager;

    public AutomationDemoViewModel()
    {
        DisplayName = "Automation";
    }

    // ========== Window Explorer ==========

    public string WindowSearchName
    {
        get => _windowSearchName;
        set => Set(ref _windowSearchName, value);
    }

    public ObservableCollection<WindowInfoItem> Windows { get; } = [];

    public WindowInfoItem? SelectedWindow
    {
        get => _selectedWindow;
        set
        {
            if (Set(ref _selectedWindow, value))
                UpdateWindowDetails();
        }
    }

    public string WindowDetails
    {
        get => _windowDetails;
        set => Set(ref _windowDetails, value);
    }

    public ICommand RefreshWindowsCommand => new RelayCommand(RefreshWindows);
    public ICommand FindWindowsCommand => new RelayCommand(FindWindows);
    public ICommand ActivateWindowCommand => new RelayCommand(() => SelectedWindow != null, ActivateWindow);
    public ICommand MinimizeWindowCommand => new RelayCommand(() => SelectedWindow != null, MinimizeWindow);
    public ICommand MaximizeWindowCommand => new RelayCommand(() => SelectedWindow != null, MaximizeWindow);
    public ICommand RestoreWindowCommand => new RelayCommand(() => SelectedWindow != null, RestoreWindow);
    public ICommand CloseWindowCommand => new RelayCommand(() => SelectedWindow != null, CloseWindow);
    public ICommand KillWindowCommand => new RelayCommand(() => SelectedWindow != null, KillWindow);
    public ICommand EnsureInScreenCommand => new RelayCommand(() => SelectedWindow != null, EnsureWindowInScreen);

    private void RefreshWindows()
    {
        Windows.Clear();
        var windows = string.IsNullOrWhiteSpace(WindowSearchName)
            ? WindowHandle.FindAll()
            : WindowHandle.FindAll(name: $"*{WindowSearchName}*");

        foreach (var w in windows)
        {
            try
            {
                Windows.Add(new WindowInfoItem
                {
                    Handle = w.Handle,
                    Name = w.Name,
                    ClassName = w.ClassName,
                    ProgramName = w.ProgramName,
                    Rect = $"{w.Rect.Left},{w.Rect.Top} {w.Rect.Width}x{w.Rect.Height}",
                    IsVisible = w.IsVisible
                });
            }
            catch
            {
                // Window may have been closed between enumeration and property read
            }
        }
    }

    private void FindWindows() => RefreshWindows();

    private void UpdateWindowDetails()
    {
        if (SelectedWindow is null)
        {
            WindowDetails = "";
            return;
        }

        try
        {
            var w = new WindowHandle(SelectedWindow.Handle);
            if (!w.IsAlive)
            {
                WindowDetails = "Window no longer exists.";
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Handle:      0x{w.Handle:X}");
            sb.AppendLine($"Name:        {w.Name}");
            sb.AppendLine($"Class:       {w.ClassName}");
            sb.AppendLine($"Program:     {w.ProgramName}");
            sb.AppendLine($"Process ID:  {w.ProcessId}");
            sb.AppendLine($"Position:    {w.Rect.Left}, {w.Rect.Top}");
            sb.AppendLine($"Size:        {w.Rect.Width} x {w.Rect.Height}");
            sb.AppendLine($"Visible:     {w.IsVisible}");
            sb.AppendLine($"Minimized:   {w.IsMinimized}");
            sb.AppendLine($"Maximized:   {w.IsMaximized}");
            sb.AppendLine($"Enabled:     {w.IsEnabled}");
            sb.AppendLine($"TopMost:     {w.IsTopMost}");
            sb.AppendLine($"Active:      {w.IsActive}");
            WindowDetails = sb.ToString();
        }
        catch (Exception ex)
        {
            WindowDetails = $"Error reading window: {ex.Message}";
        }
    }

    private void ActivateWindow()
    {
        if (SelectedWindow is null) return;
        new WindowHandle(SelectedWindow.Handle).Activate();
    }

    private void MinimizeWindow()
    {
        if (SelectedWindow is null) return;
        new WindowHandle(SelectedWindow.Handle).Minimize();
    }

    private void MaximizeWindow()
    {
        if (SelectedWindow is null) return;
        new WindowHandle(SelectedWindow.Handle).Maximize();
    }

    private void RestoreWindow()
    {
        if (SelectedWindow is null) return;
        new WindowHandle(SelectedWindow.Handle).Restore();
    }

    private void CloseWindow()
    {
        if (SelectedWindow is null) return;
        new WindowHandle(SelectedWindow.Handle).Close();
    }

    private void KillWindow()
    {
        if (SelectedWindow is null) return;

        var result = System.Windows.MessageBox.Show(
            $"Kill the process owning \"{SelectedWindow.Name}\"?\nThis will forcefully terminate the process.",
            "Kill Process",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (result != System.Windows.MessageBoxResult.Yes) return;

        try
        {
            new WindowHandle(SelectedWindow.Handle).Kill();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error: {ex.Message}", "Kill Window");
        }
    }

    private void EnsureWindowInScreen()
    {
        if (SelectedWindow is null) return;
        try
        {
            new WindowHandle(SelectedWindow.Handle).EnsureInScreen();
            UpdateWindowDetails();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error: {ex.Message}", "Ensure In Screen");
        }
    }

    // ========== Mouse & Keyboard ==========

    public string MousePosition
    {
        get => _mousePosition;
        set => Set(ref _mousePosition, value);
    }

    public string KeyStates
    {
        get => _keyStates;
        set => Set(ref _keyStates, value);
    }

    public string SendKeysText
    {
        get => _sendKeysText;
        set => Set(ref _sendKeysText, value);
    }

    public string TypeText
    {
        get => _typeText;
        set => Set(ref _typeText, value);
    }

    public string ClipboardText
    {
        get => _clipboardText;
        set => Set(ref _clipboardText, value);
    }

    public bool IsTracking
    {
        get => _isTracking;
        set => Set(ref _isTracking, value);
    }

    public ICommand StartTrackingCommand => new RelayCommand(() => !IsTracking, StartTracking);
    public ICommand StopTrackingCommand => new RelayCommand(() => IsTracking, StopTracking);
    public ICommand SendKeysCommand => new RelayCommand(DoSendKeys);
    public ICommand TypeTextCommand => new RelayCommand(DoTypeText);
    public ICommand GetClipboardCommand => new RelayCommand(DoGetClipboard);
    public ICommand SetClipboardCommand => new RelayCommand(DoSetClipboard);
    public ICommand ClearClipboardCommand => new RelayCommand(DoClearClipboard);

    private void StartTracking()
    {
        IsTracking = true;
        _trackingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _trackingTimer.Tick += OnTrackingTick;
        _trackingTimer.Start();
    }

    private void StopTracking()
    {
        _trackingTimer?.Stop();
        _trackingTimer = null;
        IsTracking = false;
    }

    private void OnTrackingTick(object? sender, EventArgs e)
    {
        try
        {
            var pos = AutoMouse.Position;
            MousePosition = $"X: {pos.X}, Y: {pos.Y}";

            var caps = AutoKeyboard.IsToggled(KeyCode.CapsLock) ? "ON" : "OFF";
            var num = AutoKeyboard.IsToggled(KeyCode.NumLock) ? "ON" : "OFF";
            var ctrl = AutoKeyboard.IsPressed(KeyCode.Control) ? "Down" : "Up";
            var shift = AutoKeyboard.IsPressed(KeyCode.Shift) ? "Down" : "Up";
            var alt = AutoKeyboard.IsPressed(KeyCode.Alt) ? "Down" : "Up";
            KeyStates = $"CapsLock: {caps}  NumLock: {num}  Ctrl: {ctrl}  Shift: {shift}  Alt: {alt}";
        }
        catch
        {
            // Ignore transient errors
        }
    }

    private void DoSendKeys()
    {
        if (string.IsNullOrWhiteSpace(SendKeysText)) return;
        try
        {
            AutoKeyboard.Send(SendKeysText);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error: {ex.Message}", "Send Keys");
        }
    }

    private void DoTypeText()
    {
        if (string.IsNullOrWhiteSpace(TypeText)) return;
        try
        {
            AutoKeyboard.SendText(TypeText);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error: {ex.Message}", "Type Text");
        }
    }

    private void DoGetClipboard()
    {
        try
        {
            ClipboardText = AutoClipboard.ContainsText() ? AutoClipboard.Text : "(no text on clipboard)";
        }
        catch (Exception ex)
        {
            ClipboardText = $"Error: {ex.Message}";
        }
    }

    private void DoSetClipboard()
    {
        if (string.IsNullOrWhiteSpace(ClipboardText)) return;
        try
        {
            AutoClipboard.Text = ClipboardText;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error: {ex.Message}", "Set Clipboard");
        }
    }

    private void DoClearClipboard()
    {
        try
        {
            AutoClipboard.Clear();
            ClipboardText = "";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error: {ex.Message}", "Clear Clipboard");
        }
    }

    // ========== Screen & Display ==========

    public string ScreenInfoText
    {
        get => _screenInfoText;
        set => Set(ref _screenInfoText, value);
    }

    public string PixelColor
    {
        get => _pixelColor;
        set => Set(ref _pixelColor, value);
    }

    public ICommand RefreshScreenInfoCommand => new RelayCommand(RefreshScreenInfo);
    public ICommand GetPixelColorCommand => new RelayCommand(GetPixelColor);

    private void RefreshScreenInfo()
    {
        try
        {
            var screens = ScreenInfo.All;
            var sb = new StringBuilder();
            sb.AppendLine($"Monitors: {screens.Length}");
            sb.AppendLine();
            foreach (var s in screens)
            {
                sb.AppendLine($"  {s.DeviceName}{(s.IsPrimary ? " (Primary)" : "")}");
                sb.AppendLine($"    Bounds:    {s.Rect.Left},{s.Rect.Top} {s.Rect.Width}x{s.Rect.Height}");
                sb.AppendLine($"    WorkArea:  {s.WorkArea.Left},{s.WorkArea.Top} {s.WorkArea.Width}x{s.WorkArea.Height}");
                sb.AppendLine();
            }

            ScreenInfoText = sb.ToString();
        }
        catch (Exception ex)
        {
            ScreenInfoText = $"Error: {ex.Message}";
        }
    }

    private void GetPixelColor()
    {
        try
        {
            var pos = AutoMouse.Position;
            var pixel = ScreenCapture.GetPixel(pos.X, pos.Y);
            var a = (pixel >> 24) & 0xFF;
            var r = (pixel >> 16) & 0xFF;
            var g = (pixel >> 8) & 0xFF;
            var b = pixel & 0xFF;
            PixelColor = $"Position: ({pos.X}, {pos.Y})  Color: #{r:X2}{g:X2}{b:X2} (A:{a} R:{r} G:{g} B:{b})";
        }
        catch (Exception ex)
        {
            PixelColor = $"Error: {ex.Message}";
        }
    }

    // ========== UI Element Inspector ==========

    public string ElementInfo
    {
        get => _elementInfo;
        set => Set(ref _elementInfo, value);
    }

    public bool IsInspecting
    {
        get => _isInspecting;
        set => Set(ref _isInspecting, value);
    }

    public ICommand InspectElementCommand => new RelayCommand(() => !IsInspecting, DoInspectElement);
    public ICommand ExpandElementCommand => new RelayCommand(() => _lastInspectedElement != null, DoExpandElement);
    public ICommand CollapseElementCommand => new RelayCommand(() => _lastInspectedElement != null, DoCollapseElement);
    public ICommand ToggleElementCommand => new RelayCommand(() => _lastInspectedElement != null, DoToggleElement);

    private UIElement? _lastInspectedElement;

    private async void DoInspectElement()
    {
        IsInspecting = true;
        ElementInfo = "Move mouse over an element... (2 seconds)";

        try
        {
            await Task.Delay(2000);

            var pos = AutoMouse.Position;
            var element = UIElement.FromPoint(pos);
            if (element is null)
            {
                ElementInfo = $"No element found at ({pos.X}, {pos.Y}).";
                return;
            }

            _lastInspectedElement?.Dispose();
            _lastInspectedElement = element;

            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Position:       ({pos.X}, {pos.Y})");
                sb.AppendLine($"Name:           {element.Name ?? "(none)"}");
                sb.AppendLine($"Role:           {element.Role} ({element.RoleText})");
                sb.AppendLine($"Value:          {element.Value ?? "(none)"}");
                sb.AppendLine($"State:          {element.State}");
                sb.AppendLine($"IsExpanded:     {element.IsExpanded}");
                sb.AppendLine($"IsCollapsed:    {element.IsCollapsed}");
                sb.AppendLine($"Rect:           {element.Rect.Left},{element.Rect.Top} {element.Rect.Width}x{element.Rect.Height}");
                sb.AppendLine($"DefaultAction:  {element.DefaultAction ?? "(none)"}");
                sb.AppendLine($"Description:    {element.Description ?? "(none)"}");
                sb.AppendLine($"Shortcut:       {element.KeyboardShortcut ?? "(none)"}");
                sb.AppendLine($"Children:       {element.ChildCount}");
                ElementInfo = sb.ToString();
            }
            catch
            {
                _lastInspectedElement?.Dispose();
                _lastInspectedElement = null;
                throw;
            }
        }
        catch (Exception ex)
        {
            ElementInfo = $"Error: {ex.Message}";
        }
        finally
        {
            IsInspecting = false;
        }
    }

    private void DoExpandElement()
    {
        if (_lastInspectedElement is null) return;
        try
        {
            _lastInspectedElement.Expand();
            ElementInfo += "\n[Expand invoked]";
        }
        catch (Exception ex)
        {
            ElementInfo += $"\nExpand error: {ex.Message}";
        }
    }

    private void DoCollapseElement()
    {
        if (_lastInspectedElement is null) return;
        try
        {
            _lastInspectedElement.Collapse();
            ElementInfo += "\n[Collapse invoked]";
        }
        catch (Exception ex)
        {
            ElementInfo += $"\nCollapse error: {ex.Message}";
        }
    }

    private void DoToggleElement()
    {
        if (_lastInspectedElement is null) return;
        try
        {
            _lastInspectedElement.Toggle();
            ElementInfo += "\n[Toggle invoked]";
        }
        catch (Exception ex)
        {
            ElementInfo += $"\nToggle error: {ex.Message}";
        }
    }

    // ========== Triggers ==========

    public ObservableCollection<string> TriggerLog { get; } = [];

    public string HotkeyText
    {
        get => _hotkeyText;
        set => Set(ref _hotkeyText, value);
    }

    public string AutotextTriggerText
    {
        get => _autotextTriggerText;
        set => Set(ref _autotextTriggerText, value);
    }

    public string AutotextReplacementText
    {
        get => _autotextReplacementText;
        set => Set(ref _autotextReplacementText, value);
    }

    public bool IsTriggersRunning
    {
        get => _isTriggersRunning;
        set => Set(ref _isTriggersRunning, value);
    }

    public ICommand AddHotkeyCommand => new RelayCommand(DoAddHotkey);
    public ICommand AddAutotextCommand => new RelayCommand(DoAddAutotext);
    public ICommand StartTriggersCommand => new RelayCommand(() => !IsTriggersRunning, DoStartTriggers);
    public ICommand StopTriggersCommand => new RelayCommand(() => IsTriggersRunning, DoStopTriggers);
    public ICommand ClearLogCommand => new RelayCommand(() => TriggerLog.Clear());

    private void DoAddHotkey()
    {
        if (string.IsNullOrWhiteSpace(HotkeyText)) return;

        _triggerManager ??= new TriggerManager();

        try
        {
            var (key, modifiers) = ParseHotkeyString(HotkeyText);
            var hotkeyDisplay = HotkeyText;
            _triggerManager.AddHotkey(key, modifiers, () =>
            {
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Hotkey: {hotkeyDisplay}");
                });
            });

            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Added hotkey: {hotkeyDisplay}");
        }
        catch (Exception ex)
        {
            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Error adding hotkey: {ex.Message}");
        }
    }

    private void DoAddAutotext()
    {
        if (string.IsNullOrWhiteSpace(AutotextTriggerText) || string.IsNullOrWhiteSpace(AutotextReplacementText))
            return;

        _triggerManager ??= new TriggerManager();

        try
        {
            var trigger = AutotextTriggerText;
            var replacement = AutotextReplacementText;
            _triggerManager.AddAutotext(trigger, replacement);
            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Added autotext: \"{trigger}\" -> \"{replacement}\"");
        }
        catch (Exception ex)
        {
            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Error adding autotext: {ex.Message}");
        }
    }

    private void DoStartTriggers()
    {
        _triggerManager ??= new TriggerManager();

        try
        {
            _triggerManager.RunAsync();
            IsTriggersRunning = true;
            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Triggers started.");
        }
        catch (Exception ex)
        {
            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Error starting triggers: {ex.Message}");
        }
    }

    private void DoStopTriggers()
    {
        try
        {
            _triggerManager?.Stop();
            _triggerManager?.Dispose();
            _triggerManager = null;
            IsTriggersRunning = false;
            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Triggers stopped.");
        }
        catch (Exception ex)
        {
            TriggerLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Error stopping triggers: {ex.Message}");
        }
    }

    private static (KeyCode key, AutoModifierKeys modifiers) ParseHotkeyString(string text)
    {
        var modifiers = AutoModifierKeys.None;
        var key = KeyCode.None;

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    modifiers |= AutoModifierKeys.Ctrl;
                    break;
                case "shift":
                    modifiers |= AutoModifierKeys.Shift;
                    break;
                case "alt":
                    modifiers |= AutoModifierKeys.Alt;
                    break;
                case "win":
                    modifiers |= AutoModifierKeys.Win;
                    break;
                default:
                    if (Enum.TryParse<KeyCode>(part, ignoreCase: true, out var parsed))
                        key = parsed;
                    else
                        throw new ArgumentException($"Unknown key: '{part}'");
                    break;
            }
        }

        if (key == KeyCode.None)
            throw new ArgumentException("No key specified in hotkey string.");

        return (key, modifiers);
    }

    // ========== Lifecycle ==========

    protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            StopTracking();

            _lastInspectedElement?.Dispose();
            _lastInspectedElement = null;

            if (_triggerManager != null)
            {
                _triggerManager.Stop();
                _triggerManager.Dispose();
                _triggerManager = null;
                IsTriggersRunning = false;
            }
        }

        await base.OnDeactivateAsync(close, cancellationToken);
    }
}

public class WindowInfoItem
{
    public nint Handle { get; init; }
    public string Name { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string ProgramName { get; init; } = "";
    public string Rect { get; init; } = "";
    public bool IsVisible { get; init; }
    public override string ToString() => $"{Name} ({ClassName}) [{ProgramName}]";
}

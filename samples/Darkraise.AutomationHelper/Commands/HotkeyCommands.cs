using System.Windows.Input;

namespace Darkraise.AutomationHelper.Commands;

public static class HotkeyCommands
{
    // F2, F3, F4 are now system-wide global hotkeys (RegisteredHotkey in ShellViewModel).
    // They work even when the app is unfocused — hover over any window/element and press.

    public static RoutedUICommand Refresh { get; } = new("Refresh", nameof(Refresh), typeof(HotkeyCommands),
        [new KeyGesture(Key.F5)]);

    public static RoutedUICommand CaptureFullScreen { get; } = new("Full Screen Capture", nameof(CaptureFullScreen), typeof(HotkeyCommands),
        [new KeyGesture(Key.F6)]);

    public static RoutedUICommand CaptureRegion { get; } = new("Capture Region", nameof(CaptureRegion), typeof(HotkeyCommands),
        [new KeyGesture(Key.F7)]);

    // Contextual — active tool only
    public static RoutedUICommand HighlightElement { get; } = new("Highlight Element", nameof(HighlightElement), typeof(HotkeyCommands),
        [new KeyGesture(Key.F8)]);

    public static RoutedUICommand CopyCode { get; } = new("Copy Code", nameof(CopyCode), typeof(HotkeyCommands),
        [new KeyGesture(Key.F9)]);

    public static RoutedUICommand SaveImage { get; } = new("Save Image", nameof(SaveImage), typeof(HotkeyCommands),
        [new KeyGesture(Key.F10)]);

    public static RoutedUICommand CopyHex { get; } = new("Copy Hex", nameof(CopyHex), typeof(HotkeyCommands),
        [new KeyGesture(Key.F11)]);

    public static RoutedUICommand TestFind { get; } = new("Test Find", nameof(TestFind), typeof(HotkeyCommands),
        [new KeyGesture(Key.F4)]);
}

using System.Windows.Media;

namespace Darkraise.AutomationHelper.Models;

public class RecordedAction
{
    public RecordedActionType Type { get; init; }
    public string Description { get; init; } = "";
    public string GeneratedCode { get; init; } = "";
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public TimeSpan DelayFromPrevious { get; set; }

    public SolidColorBrush TypeColor =>
        Type switch
        {
            RecordedActionType.KeyPress => new SolidColorBrush(Color.FromRgb(100, 180, 255)),
            RecordedActionType.Text => new SolidColorBrush(Color.FromRgb(100, 220, 100)),
            RecordedActionType.MouseClick => new SolidColorBrush(Color.FromRgb(255, 160, 60)),
            RecordedActionType.MouseMove => new SolidColorBrush(Color.FromRgb(220, 220, 100)),
            RecordedActionType.MouseWheel => new SolidColorBrush(Color.FromRgb(180, 130, 220)),
            RecordedActionType.MouseDrag => new SolidColorBrush(Color.FromRgb(255, 130, 130)),
            RecordedActionType.WindowContext => new SolidColorBrush(Color.FromRgb(150, 150, 150)),
            RecordedActionType.Delay => new SolidColorBrush(Color.FromRgb(100, 100, 100)),
            _ => new SolidColorBrush(Colors.White),
        };

    public string TypeLabel =>
        Type switch
        {
            RecordedActionType.KeyPress => "KEY",
            RecordedActionType.Text => "TXT",
            RecordedActionType.MouseClick => "CLK",
            RecordedActionType.MouseMove => "MOV",
            RecordedActionType.MouseWheel => "WHL",
            RecordedActionType.MouseDrag => "DRG",
            RecordedActionType.WindowContext => "WND",
            RecordedActionType.Delay => "DLY",
            _ => "???",
        };
}

public enum RecordedActionType
{
    KeyPress,
    Text,
    MouseClick,
    MouseMove,
    MouseWheel,
    MouseDrag,
    WindowContext,
    Delay,
}

using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.Models;

public class CapturedRegion
{
    public AutoRect Rect { get; init; }
    public string CaptureMode { get; init; } = "Region";
    public DateTime CapturedAt { get; init; } = DateTime.Now;
}

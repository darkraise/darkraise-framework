using System.Windows.Media.Imaging;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.Models;

public class CapturedTemplate
{
    public ImageData ImageData { get; init; } = ImageData.Empty;
    public BitmapSource? Preview { get; init; }
    public string? FilePath { get; set; }
    public AutoRect CapturedRegion { get; init; }
    public DateTime CapturedAt { get; init; } = DateTime.Now;
    public string DisplayInfo => $"{ImageData.Width}x{ImageData.Height}px";
}

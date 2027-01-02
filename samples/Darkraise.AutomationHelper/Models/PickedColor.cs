using System.Windows.Media;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.Models;

public class PickedColor
{
    public PixelColor Color { get; init; }
    public AutoPoint Position { get; init; }
    public string Hex => Color.ToString();
    public string Rgb => $"({Color.R}, {Color.G}, {Color.B})";
    public SolidColorBrush SwatchBrush => field ??= new(System.Windows.Media.Color.FromRgb(Color.R, Color.G, Color.B));
    public DateTime PickedAt { get; init; } = DateTime.Now;
}

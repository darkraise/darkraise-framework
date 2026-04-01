using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class IconsView : ViewBase<IconsViewModel>
{
    private static readonly IconKind[] DisplayIcons =
    [
        IconKind.Home, IconKind.Search, IconKind.Settings, IconKind.User,
        IconKind.Heart, IconKind.Star, IconKind.Bell, IconKind.Mail,
        IconKind.Calendar, IconKind.Clock, IconKind.Camera, IconKind.Image,
        IconKind.File, IconKind.Folder, IconKind.Download, IconKind.Upload,
        IconKind.Save, IconKind.Trash2, IconKind.Pencil, IconKind.Copy,
        IconKind.Eye, IconKind.EyeOff, IconKind.Lock, IconKind.Unlock,
        IconKind.Check, IconKind.X, IconKind.Plus, IconKind.Minus,
        IconKind.ChevronLeft, IconKind.ChevronRight, IconKind.ChevronUp, IconKind.ChevronDown,
        IconKind.ArrowLeft, IconKind.ArrowRight, IconKind.ArrowUp, IconKind.ArrowDown,
        IconKind.AlertCircle, IconKind.AlertTriangle, IconKind.Info, IconKind.HelpCircle,
        IconKind.Sun, IconKind.Moon, IconKind.Cloud, IconKind.Zap,
        IconKind.Globe, IconKind.Map, IconKind.Navigation, IconKind.Compass,
        IconKind.Wifi, IconKind.Bluetooth, IconKind.Battery, IconKind.BatteryCharging,
        IconKind.Monitor, IconKind.Smartphone, IconKind.Tablet, IconKind.Laptop,
        IconKind.Play, IconKind.Pause, IconKind.SkipBack, IconKind.SkipForward,
        IconKind.Maximize, IconKind.Minimize, IconKind.RotateCcw, IconKind.RotateCw,
        IconKind.Share, IconKind.ExternalLink, IconKind.Link, IconKind.Unlink,
        IconKind.Code, IconKind.Terminal, IconKind.Database, IconKind.Server,
        IconKind.GitBranch, IconKind.GitCommit, IconKind.GitMerge, IconKind.GitPullRequest,
        IconKind.Filter, IconKind.SlidersHorizontal, IconKind.Layers, IconKind.Layout,
    ];

    protected override Control BuildView(IconsViewModel vm)
    {
        var iconItems = new Control[DisplayIcons.Length];
        for (int i = 0; i < DisplayIcons.Length; i++)
        {
            var kind = DisplayIcons[i];
            iconItems[i] = View.Stack(Orientation.Vertical, 4,
                View.Icon(kind).Size(20),
                View.Label(kind.ToString()).FontSize(FontSize.Sm).Muted().Center()
            ).Padding(8).Width(90).Height(64).Build();
        }

        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Icons").FontSize(FontSize.Xl).Bold(),
                View.Label($"Showing {DisplayIcons.Length} of the available Lucide icons. All icons render via GDI+ SVG path parsing.").Muted(),

                View.Divider(),

                // Icon sizes
                View.Label("Icon Sizes").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Horizontal, 16,
                    View.Stack(Orientation.Vertical, 4,
                        View.Icon(IconKind.Heart).Size(12),
                        View.Label("12px").FontSize(FontSize.Sm).Muted()
                    ),
                    View.Stack(Orientation.Vertical, 4,
                        View.Icon(IconKind.Heart).Size(16),
                        View.Label("16px").FontSize(FontSize.Sm).Muted()
                    ),
                    View.Stack(Orientation.Vertical, 4,
                        View.Icon(IconKind.Heart).Size(20),
                        View.Label("20px").FontSize(FontSize.Sm).Muted()
                    ),
                    View.Stack(Orientation.Vertical, 4,
                        View.Icon(IconKind.Heart).Size(24),
                        View.Label("24px").FontSize(FontSize.Sm).Muted()
                    ),
                    View.Stack(Orientation.Vertical, 4,
                        View.Icon(IconKind.Heart).Size(32),
                        View.Label("32px").FontSize(FontSize.Sm).Muted()
                    ),
                    View.Stack(Orientation.Vertical, 4,
                        View.Icon(IconKind.Heart).Size(48),
                        View.Label("48px").FontSize(FontSize.Sm).Muted()
                    )
                ),

                View.Divider(),

                // Icon colors
                View.Label("Icon Colors").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Horizontal, 16,
                    View.Icon(IconKind.Circle).Size(24).Color(ThemeColor.Default),
                    View.Icon(IconKind.Circle).Size(24).Color(ThemeColor.Primary),
                    View.Icon(IconKind.Circle).Size(24).Color(ThemeColor.Destructive),
                    View.Icon(IconKind.Circle).Size(24).Color(ThemeColor.Success),
                    View.Icon(IconKind.Circle).Size(24).Color(ThemeColor.Warning),
                    View.Icon(IconKind.Circle).Size(24).Color(ThemeColor.Muted)
                ),

                View.Divider(),

                // Icon gallery
                View.Label("Icon Gallery").FontSize(FontSize.Lg).Bold(),
                View.Flow(4, 4, iconItems),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class PageChromeView : ViewBase<PageChromeViewModel>
{
    protected override Control BuildView(PageChromeViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Page Chrome").FontSize(FontSize.Xl).Bold(),
                View.Label("Composite layout pieces for app-level navigation: PageHeader, BrandLogo, Breadcrumb, NotificationBell, UserMenu, ErrorLayout, ThemeSwitcher.").Muted(),
                View.Divider(),

                View.Label("BrandLogo").FontSize(FontSize.Lg).Bold(),
                new BrandLogo { Name = "Darkraise", Initial = "D", ShowName = true, Width = 200 },

                View.Divider(),
                View.Label("Breadcrumb").FontSize(FontSize.Lg).Bold(),
                new Breadcrumb { Items = ["Home", "Products", "Categories", "Audio"] },

                View.Divider(),
                View.Label("PageHeader").FontSize(FontSize.Lg).Bold(),
                new PageHeader
                {
                    Breadcrumbs = ["Dashboard", "Orders"],
                    Title = "Recent Orders",
                    Description = "Last 30 days. Sorted by date.",
                    Width = 720,
                    Height = 100,
                },

                View.Divider(),
                View.Label("NotificationBell").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Horizontal, 24,
                    new NotificationBell { UnreadCount = 0 },
                    new NotificationBell { UnreadCount = 3 },
                    new NotificationBell { UnreadCount = 128 }
                ),

                View.Divider(),
                View.Label("UserMenu").FontSize(FontSize.Lg).Bold(),
                View.Label("Avatar + dropdown menu composite.").Muted(),
                BuildUserMenu(),

                View.Divider(),
                View.Label("ThemeSwitcher").FontSize(FontSize.Lg).Bold(),
                View.Label("Live axis pickers — flip any axis to see all controls refresh.").Muted(),
                new ThemeSwitcher { Width = 320 },

                View.Divider(),
                View.Label("ErrorLayout").FontSize(FontSize.Lg).Bold(),
                View.Label("Centred status-code page (404 / 403 / 500).").Muted(),
                new ErrorLayout { StatusCode = "404", Title = "Page not found", Description = "We couldn't find what you were looking for.", Width = 720, Height = 320 },

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildUserMenu()
    {
        var um = new UserMenu();
        um.Initials = "JD";
        um.AddItem("Profile", () => { });
        um.AddItem("Account", () => { });
        um.AddSeparator();
        um.AddItem("Sign out", () => { });
        return um;
    }
}

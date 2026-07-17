namespace Darkraise.Win32UIShowcase.Launcher;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Shared;

public sealed class LauncherView : ViewBase<LauncherViewModel>
{
    protected override Control BuildView(LauncherViewModel vm)
    {
        var themeToggle = View.Button().Variant(ButtonVariant.Ghost).Build();
        // Track theme changes from anywhere (the toggle itself, an app window, the capture
        // harness) — the launcher view lives for the whole process, so no unsubscribe.
        void UpdateToggleIcon() => themeToggle.Icon = ThemeManager.Theme == AppTheme.Dark ? IconKind.Sun : IconKind.Moon;
        UpdateToggleIcon();
        ThemeManager.TokensChanged += UpdateToggleIcon;
        themeToggle.Click += vm.ToggleTheme;

        var heading = View.VStack(
                View.Label("Darkraise Showcase").FontSize(FontSize.Lg).Bold(),
                View.Label("Four apps built on the Win32UI framework. Each opens in its own window.").Muted()
            )
            .Gap(StackGap.Xs)
            .Build();
        var header = View.DockPanel().Dock(themeToggle, DockPosition.Right).Fill(heading).Build();

        var cards = View.WrapPanel([.. vm.Apps.Select(app => BuildCard(vm, app))]).Spacing(16, 16).Build();

        var page = View.VStack(header, cards).Gap(StackGap.Lg).Build();
        page.Padding = new Padding(24);
        var scroll = View.ScrollViewer(page).Build();

        var root = new Panel { Surface = SurfaceLevel.Background };
        root.Add(scroll);
        return root;
    }

    private static Control BuildCard(LauncherViewModel vm, ShowcaseAppDescriptor app)
    {
        Control markControl =
            app.Mark.Length > 0
                ? new AppMark { Letter = app.Mark, TileSize = 20 }
                : View.Icon(app.Icon).Size(20).Color(ThemeColor.Primary).Build();

        var title = View.Label(app.Title).Bold().Build();
        var stage = View.Label($"Stage {app.Stage}").FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build();
        var head = View.HStack(markControl, title).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        var tagline = View.Label(app.Tagline).FontSize(FontSize.Sm).Muted().Wrap().Build();

        var card = new AppCard { Width = 300 };
        card.Add(head);
        card.Add(tagline);
        card.Add(stage);
        MakeInert(card);
        card.Click += () => vm.Open(app);
        return card;
    }

    // The whole card is the click/hover/focus target — display children must not
    // intercept the hit-test (deepest-hit rule).
    private static void MakeInert(Control control)
    {
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            {
                child.IsHitTestVisible = false;
                MakeInert(child);
            }
    }

    private sealed class AppCard : Card
    {
        public AppCard()
        {
            Focusable = true;
            Cursor = CursorType.Hand;
        }

        protected override bool ActivatesOnEnter => true;
        protected override bool ActivatesOnSpace => true;

        protected override BoxStyle ComputeBoxStyle()
        {
            var style = base.ComputeBoxStyle();
            if (IsPressed)
                style = style with { Background = Tokens.PressStepFor(HostSurface, SurfaceLevel.Raised) };
            else if (IsHovered)
                style = style with { Background = Tokens.HoverStepFor(HostSurface, SurfaceLevel.Raised) };
            if (IsFocusVisible)
                style = style with { FocusRing = FocusRing.Default(Tokens) };
            return style;
        }

        protected override void OnMouseEnter()
        {
            base.OnMouseEnter();
            InvalidateBoxStyle();
        }

        protected override void OnMouseLeave()
        {
            base.OnMouseLeave();
            InvalidateBoxStyle();
        }
    }
}

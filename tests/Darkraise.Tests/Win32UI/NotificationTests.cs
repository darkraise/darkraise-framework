namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class NotificationVisualsTests
{
    public NotificationVisualsTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(SemanticVariant.Success, IconKind.CircleCheck)]
    [InlineData(SemanticVariant.Warning, IconKind.TriangleAlert)]
    [InlineData(SemanticVariant.Destructive, IconKind.CircleX)]
    [InlineData(SemanticVariant.Info, IconKind.Info)]
    [InlineData(SemanticVariant.Accent, IconKind.Sparkles)]
    [InlineData(SemanticVariant.Default, IconKind.Bell)]
    public void Resolve_maps_variant_to_icon(SemanticVariant variant, IconKind expected)
    {
        var (_, icon) = NotificationVisuals.Resolve(variant, ThemeManager.Current);
        Assert.Equal(expected, icon);
    }
}

[Collection("ThemeManager")]
public class NotificationCardTests
{
    public NotificationCardTests() => ThemeManager.Initialize();

    [Fact]
    public void ShowClose_defaults_true() => Assert.True(new NotificationCard().ShowClose);

    [Fact]
    public void Content_replaces_builtin_body()
    {
        var card = new NotificationCard { Message = "hi" };
        Assert.False(card.HasContentForTest);
        card.Content = new Panel { Height = 40, IsVisualNode = true };
        Assert.True(card.HasContentForTest);
        card.Content = null;
        Assert.False(card.HasContentForTest);
    }

    [Fact]
    public void Height_grows_with_content()
    {
        var small = new NotificationCard
        {
            Content = new Panel { Height = 40, IsVisualNode = true },
        };
        var tall = new NotificationCard
        {
            Content = new Panel { Height = 160, IsVisualNode = true },
        };
        int sh = small.MeasureOverride(new Size(NotificationCard.DefaultWidth, 1000)).Height;
        int th = tall.MeasureOverride(new Size(NotificationCard.DefaultWidth, 1000)).Height;
        Assert.True(th > sh);
    }

    [Fact]
    public void Empty_card_uses_min_height()
    {
        var card = new NotificationCard
        {
            Content = new Panel { Height = 10, IsVisualNode = true },
        };
        int h = card.MeasureOverride(new Size(NotificationCard.DefaultWidth, 1000)).Height;
        Assert.True(h >= 56); // clamped to the minimum
    }

    [Fact]
    public void CloseRequested_fires_on_close()
    {
        var card = new NotificationCard();
        bool fired = false;
        card.CloseRequested += () => fired = true;
        card.ClickCloseForTest();
        Assert.True(fired);
    }
}

[Collection("ThemeManager")]
public class ToastTests
{
    public ToastTests() => ThemeManager.Initialize();

    [Fact]
    public void Show_with_no_owner_window_is_a_noop()
    {
        int before = Toast.ActiveCountForTest;
        var toast = Toast.Show((Darkraise.Win32UI.Controls.Window?)null, "no window");
        Assert.Null(toast);
        Assert.Equal(before, Toast.ActiveCountForTest);
    }

    [Fact]
    public void Show_from_unparented_control_is_a_noop()
    {
        // A control not attached to a window has no OwnerWindow → window-scoped toast can't show.
        var orphan = new Button();
        int before = Toast.ActiveCountForTest;
        Assert.Null(Toast.Show(orphan, "x"));
        Assert.Equal(before, Toast.ActiveCountForTest);
    }
}

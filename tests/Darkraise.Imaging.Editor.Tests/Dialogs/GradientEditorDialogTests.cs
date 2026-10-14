using System.Reflection;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;

public sealed class GradientEditorDialogTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly ColorRgba Blue = new(0, 0, 255, 255);

    private static ModalDialog Open(Window window, out Task<GradientStopModel?> edited)
    {
        edited = GradientEditorDialog.EditAsync(window, new GradientStopModel(Red, Blue), TestContext.Current.CancellationToken);
        return Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);
    }

    private static T Find<T>(ModalDialog dialog, string name)
        where T : Control => DialogFixtures.Descendants(dialog.Content!).OfType<T>().Single(c => c.Name == name);

    private static Button ButtonIn(Control root, string text) =>
        DialogFixtures.Descendants(root).OfType<Button>().Single(b => b.Text == text);

    /// <summary>Raises <see cref="Control.Click"/> as a real click would; the field-like event can only be
    /// raised from inside <see cref="Control"/>.</summary>
    private static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(nameof(Control.Click), BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action?)field!.GetValue(control))?.Invoke();
    }

    [Fact]
    public void TheFirstColorStopIsSelectedWhenItOpens()
    {
        using var window = new Window();
        var dialog = Open(window, out _);

        Assert.Equal(new Color(255, 0, 0), Find<ColorPicker>(dialog, "stopColor").Value);
        Assert.Equal(0, Find<ValueField>(dialog, "position").Value);
    }

    [Fact]
    public void ApplyToStopSitsWithTheFieldsAndTheFooterKeepsCancelAndOk()
    {
        using var window = new Window();
        var dialog = Open(window, out _);

        var footer = DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().Select(b => b.Text).ToArray();
        Assert.Equal(new[] { "Cancel", "OK" }, footer);
        Assert.NotNull(ButtonIn(dialog.Content!, "Apply to stop"));
    }

    [Fact]
    public async Task AColorAppliedToTheStopIsWhatOkReturns()
    {
        using var window = new Window();
        var dialog = Open(window, out var edited);

        Find<ColorPicker>(dialog, "stopColor").Value = new Color(0, 255, 0);
        RaiseClick(ButtonIn(dialog.Content!, "Apply to stop"));
        RaiseClick(ButtonIn(dialog.Footer!, "OK"));

        var result = Assert.IsType<GradientStopModel>(await edited);
        Assert.Equal(new ColorRgba(0, 255, 0, 255), result.Colors.Stops[0].Value);
    }
}

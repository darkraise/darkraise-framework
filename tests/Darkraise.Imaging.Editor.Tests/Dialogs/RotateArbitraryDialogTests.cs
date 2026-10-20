using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Win32UI.Controls;
using Xunit;
using static Darkraise.Imaging.Editor.Tests.ControlClicks;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class RotateArbitraryDialogTests
{
    private static ModalDialog Open(Window window, out Task<double?> asked)
    {
        asked = RotateArbitraryDialog.AskAsync(window, TestContext.Current.CancellationToken);
        return Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);
    }

    private static T Find<T>(ModalDialog dialog, string name)
        where T : Control => DialogFixtures.Descendants(dialog.Content!).OfType<T>().Single(c => c.Name == name);

    [Fact]
    public void TurningTheDialMovesTheField()
    {
        using var window = new Window();
        var dialog = Open(window, out _);

        Find<AngleSlider>(dialog, "angleDial").ValueDegrees = 90;

        Assert.Equal(90, Find<ValueField>(dialog, "angle").Value);
    }

    [Fact]
    public async Task ATypedNegativeAngleTurnsTheDialAndIsReturnedAsTyped()
    {
        using var window = new Window();
        var dialog = Open(window, out var asked);
        var field = Find<ValueField>(dialog, "angle");

        field.Value = -45;

        Assert.Equal(315f, Find<AngleSlider>(dialog, "angleDial").ValueDegrees);
        Assert.Equal(-45, field.Value);
        RaiseClick(DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().Single(b => b.Text == "OK"));
        Assert.Equal(-45, await asked);
    }
}

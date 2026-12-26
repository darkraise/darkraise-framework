using Darkraise.Win32UI.Automation.Dialog;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Dialog;

public class InputDialogLayoutTests
{
    [Fact]
    public void At100Percent_TheDialogKeepsItsSizes() =>
        Assert.Equal(
            new InputDialogLayout(
                400,
                160,
                Prompt: AutoRect.FromXYWH(12, 12, 360, 20),
                Edit: AutoRect.FromXYWH(12, 38, 360, 24),
                Ok: AutoRect.FromXYWH(206, 74, 80, 26),
                Cancel: AutoRect.FromXYWH(292, 74, 80, 26)
            ),
            InputDialogLayout.For(96, 12)
        );

    [Fact]
    public void At150Percent_EverySizeIsHalfAsLargeAgain() =>
        Assert.Equal(
            new InputDialogLayout(
                600,
                240,
                Prompt: AutoRect.FromXYWH(18, 18, 540, 30),
                Edit: AutoRect.FromXYWH(18, 57, 540, 36),
                Ok: AutoRect.FromXYWH(309, 111, 120, 39),
                Cancel: AutoRect.FromXYWH(438, 111, 120, 39)
            ),
            InputDialogLayout.For(144, 18)
        );

    [Fact]
    public void At200Percent_EverySizeIsTwiceAsLarge() =>
        Assert.Equal(
            new InputDialogLayout(
                800,
                320,
                Prompt: AutoRect.FromXYWH(24, 24, 720, 40),
                Edit: AutoRect.FromXYWH(24, 76, 720, 48),
                Ok: AutoRect.FromXYWH(412, 148, 160, 52),
                Cancel: AutoRect.FromXYWH(584, 148, 160, 52)
            ),
            InputDialogLayout.For(192, 24)
        );

    [Fact]
    public void ALargerWindowsTextSize_EnlargesTheDialogWithItsFont() =>
        Assert.Equal(InputDialogLayout.For(144, 18), InputDialogLayout.For(96, 18));

    [Fact]
    public void ASmallMessageFont_LeavesTheSizesOfTheScale() =>
        Assert.Equal(InputDialogLayout.For(144, 18), InputDialogLayout.For(144, 10));
}

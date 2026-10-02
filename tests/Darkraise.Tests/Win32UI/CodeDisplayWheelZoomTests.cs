namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Ctrl+wheel over the editor, driven through the window's own wheel router: one request per full
/// notch, fractions added up, and every wheel the zoom does not want left for the scroll walk.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayWheelZoomTests
{
    public CodeDisplayWheelZoomTests() => ThemeManager.Initialize();

    private static (CodeDisplay Editor, List<CodeZoomRequest> Requests) Editor(bool wheelZoom = true)
    {
        var editor = new CodeDisplay
        {
            Code = "alpha\nbeta",
            Width = 600,
            Height = 400,
            WheelZoom = wheelZoom,
        };
        var requests = new List<CodeZoomRequest>();
        editor.ZoomRequested += requests.Add;
        return (editor, requests);
    }

    private static bool Wheel(CodeDisplay editor, int delta, KeyModifiers modifiers, bool horizontal = false)
    {
        var args = new MouseWheelEventArgs(delta, horizontal, modifiers, 10, 10);
        return WheelRouter.Dispatch(editor, in args);
    }

    [Fact]
    public void WheelZoom_IsOffByDefault() => Assert.False(new CodeDisplay().WheelZoom);

    [Fact]
    public void OneNotchUpWithCtrl_AsksForOneStepIn()
    {
        var (editor, requests) = Editor();

        Assert.True(Wheel(editor, 120, KeyModifiers.Ctrl));
        Assert.Equal(new[] { CodeZoomRequest.In }, requests);
    }

    [Fact]
    public void OneNotchDownWithCtrl_AsksForOneStepOut()
    {
        var (editor, requests) = Editor();

        Assert.True(Wheel(editor, -120, KeyModifiers.Ctrl));
        Assert.Equal(new[] { CodeZoomRequest.Out }, requests);
    }

    [Fact]
    public void ThreeThirdNotches_MakeOneStep()
    {
        var (editor, requests) = Editor();

        Assert.True(Wheel(editor, 40, KeyModifiers.Ctrl));
        Assert.True(Wheel(editor, 40, KeyModifiers.Ctrl));
        Assert.Empty(requests);
        Assert.True(Wheel(editor, 40, KeyModifiers.Ctrl));
        Assert.Equal(new[] { CodeZoomRequest.In }, requests);
    }

    [Fact]
    public void TwoNotchesInOneEvent_MakeTwoSteps()
    {
        var (editor, requests) = Editor();

        Assert.True(Wheel(editor, 240, KeyModifiers.Ctrl));
        Assert.Equal(new[] { CodeZoomRequest.In, CodeZoomRequest.In }, requests);
    }

    [Fact]
    public void AReversal_DropsWhatHadBuiltUpTheOtherWay()
    {
        var (editor, requests) = Editor();

        Assert.True(Wheel(editor, 80, KeyModifiers.Ctrl));
        Assert.True(Wheel(editor, -120, KeyModifiers.Ctrl));
        Assert.Equal(new[] { CodeZoomRequest.Out }, requests);
    }

    [Fact]
    public void AWheelThatIsNotAZoom_EndsTheGesture()
    {
        var (editor, requests) = Editor();

        Assert.True(Wheel(editor, 80, KeyModifiers.Ctrl));
        Assert.False(Wheel(editor, 120, KeyModifiers.None));
        Assert.True(Wheel(editor, 80, KeyModifiers.Ctrl));
        Assert.Empty(requests);
    }

    [Fact]
    public void CtrlAlt_IsNotAZoom()
    {
        var (editor, requests) = Editor();

        Assert.False(Wheel(editor, 120, KeyModifiers.Ctrl | KeyModifiers.Alt));
        Assert.Empty(requests);
    }

    [Fact]
    public void APlainWheel_IsLeftToScroll()
    {
        var (editor, requests) = Editor();

        Assert.False(Wheel(editor, 120, KeyModifiers.None));
        Assert.Empty(requests);
    }

    [Fact]
    public void AHorizontalWheel_IsLeftToScroll()
    {
        var (editor, requests) = Editor();

        Assert.False(Wheel(editor, 120, KeyModifiers.Ctrl, horizontal: true));
        Assert.Empty(requests);
    }

    [Fact]
    public void WithWheelZoomOff_CtrlWheelIsLeftToScroll()
    {
        var (editor, requests) = Editor(wheelZoom: false);

        Assert.False(Wheel(editor, 120, KeyModifiers.Ctrl));
        Assert.Empty(requests);
    }

    [Fact]
    public void WithoutASubscriber_TheWheelResizesTheEditorItself()
    {
        var editor = new CodeDisplay { Code = "alpha", WheelZoom = true };
        float before = editor.FontSize;

        Assert.True(Wheel(editor, 120, KeyModifiers.Ctrl));
        Assert.Equal(before + 1f, editor.FontSize);
    }
}

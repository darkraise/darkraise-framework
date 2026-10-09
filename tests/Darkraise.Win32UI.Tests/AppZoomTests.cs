namespace Darkraise.Win32UI.Tests;

using System.Text.Json;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

[Collection("UiZoom")]
public sealed class AppZoomTests : IDisposable
{
    private static readonly string[] Eight =
    [
        "Ctrl+=",
        "Ctrl+Shift+=",
        "Ctrl+NumpadAdd",
        "Ctrl+-",
        "Ctrl+Shift+-",
        "Ctrl+NumpadSubtract",
        "Ctrl+0",
        "Ctrl+Numpad0",
    ];

    public AppZoomTests() => AppZoom.ResetForTest();

    public void Dispose() => AppZoom.ResetForTest();

    [Theory]
    [InlineData(0, "100%")]
    [InlineData(1, "120%")]
    [InlineData(2, "144%")]
    [InlineData(-2, "69%")]
    [InlineData(8, "430%")]
    [InlineData(-8, "23%")]
    public void SetLevel_FollowsTheLadder(int level, string percent)
    {
        AppZoom.SetLevel(level);

        Assert.Equal(level, AppZoom.Level);
        Assert.Equal(percent, AppZoom.Percent);
        Assert.Equal(MathF.Pow(1.2f, level), AppZoom.Factor, 4);
    }

    [Fact]
    public void SetLevel_ClampsToTheLadder()
    {
        AppZoom.SetLevel(400);
        Assert.Equal(8, AppZoom.Level);

        AppZoom.SetLevel(-400);
        Assert.Equal(-8, AppZoom.Level);
    }

    [Fact]
    public void SetLevel_PushesTheFactorToUiZoom()
    {
        AppZoom.SetLevel(2);

        Assert.Equal(AppZoom.Factor, UiZoom.Factor, 4);
    }

    [Fact]
    public void Changed_RaisedOnlyOnARealChange_AfterUiZoomMoved()
    {
        int raised = 0;
        float seen = 0f;
        AppZoom.Changed += () =>
        {
            raised++;
            seen = UiZoom.Factor;
        };

        AppZoom.SetLevel(3);
        AppZoom.SetLevel(3);

        Assert.Equal(1, raised);
        Assert.Equal(MathF.Pow(1.2f, 3), seen, 4);
    }

    [Fact]
    public void Steps_MoveByOneAndStopAtTheEnds()
    {
        AppZoom.ZoomIn();
        Assert.Equal(1, AppZoom.Level);
        AppZoom.ZoomOut();
        AppZoom.ZoomOut();
        Assert.Equal(-1, AppZoom.Level);
        AppZoom.Reset();
        Assert.Equal(0, AppZoom.Level);

        AppZoom.SetLevel(8);
        AppZoom.ZoomIn();
        Assert.Equal(8, AppZoom.Level);
        AppZoom.SetLevel(-8);
        AppZoom.ZoomOut();
        Assert.Equal(-8, AppZoom.Level);
    }

    [Theory]
    [InlineData("Ctrl+=", 3)]
    [InlineData("Ctrl+Shift+=", 3)]
    [InlineData("Ctrl+NumpadAdd", 3)]
    [InlineData("Ctrl+-", 1)]
    [InlineData("Ctrl+Shift+-", 1)]
    [InlineData("Ctrl+NumpadSubtract", 1)]
    [InlineData("Ctrl+0", 0)]
    [InlineData("Ctrl+Numpad0", 0)]
    public void HandleChord_Enabled_ActsOnEachOfTheEight(string text, int expected)
    {
        AppZoom.Enable(true);
        AppZoom.SetLevel(2);

        Assert.True(AppZoom.HandleChord(KeyChord.Parse(text)));
        Assert.Equal(expected, AppZoom.Level);
    }

    [Theory]
    [InlineData("Ctrl+Alt+=")]
    [InlineData("Ctrl+Alt+-")]
    [InlineData("Ctrl+Alt+0")]
    [InlineData("Ctrl+Alt+NumpadAdd")]
    [InlineData("=")]
    [InlineData("-")]
    [InlineData("Shift+=")]
    [InlineData("Ctrl+S")]
    [InlineData("Ctrl+Shift+P")]
    public void HandleChord_LeavesOtherChordsAlone(string text)
    {
        AppZoom.Enable(true);
        var chord = KeyChord.Parse(text);

        Assert.False(AppZoom.ClaimsChord(chord));
        Assert.False(AppZoom.HandleChord(chord));
        Assert.Equal(0, AppZoom.Level);
    }

    [Fact]
    public void HandleChord_Suspended_ActsOnNothing_WhileClaimsChordStillAnswers()
    {
        AppZoom.Enable(true);
        AppZoom.ChordsSuspended = true;

        foreach (string text in Eight)
        {
            var chord = KeyChord.Parse(text);
            Assert.True(AppZoom.ClaimsChord(chord), text);
            Assert.False(AppZoom.HandleChord(chord), text);
        }
        Assert.Equal(0, AppZoom.Level);

        AppZoom.ChordsSuspended = false;
        Assert.True(AppZoom.HandleChord(KeyChord.Parse("Ctrl+=")));
        Assert.Equal(1, AppZoom.Level);
    }

    [Fact]
    public void HandleChord_NotEnabled_ActsOnNothing()
    {
        Assert.False(AppZoom.Enabled);

        foreach (string text in Eight)
            Assert.False(AppZoom.HandleChord(KeyChord.Parse(text)), text);
        Assert.True(AppZoom.ClaimsChord(KeyChord.Parse("Ctrl+=")));
        Assert.Equal(0, AppZoom.Level);
    }

    [Fact]
    public void ResetForTest_RestoresEveryPieceOfState()
    {
        int raised = 0;
        AppZoom.Enable(true);
        AppZoom.ChordsSuspended = true;
        AppZoom.SetLevel(4);
        AppZoom.Changed += () => raised++;

        AppZoom.ResetForTest();
        AppZoom.SetLevel(1);

        Assert.False(AppZoom.Enabled);
        Assert.False(AppZoom.ChordsSuspended);
        Assert.Equal(0, raised);
        AppZoom.ResetForTest();
        Assert.Equal(0, AppZoom.Level);
        Assert.Equal(1f, UiZoom.Factor);
    }

    [Fact]
    public void ZoomState_SerializesCamelCase()
    {
        string json = JsonSerializer.Serialize(new ZoomState { Level = 3 }, ZoomStateJsonContext.Default.ZoomState);

        Assert.Contains("\"level\": 3", json);
    }
}

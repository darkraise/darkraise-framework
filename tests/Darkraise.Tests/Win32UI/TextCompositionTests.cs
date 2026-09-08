namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;

public sealed class TextCompositionTests
{
    [Fact]
    public void CompositionIsSeparateFromOneCommittedResult()
    {
        List<TextInputEvent> events = [];
        var host = new TextCompositionHost(events.Add, () => Assert.Fail("Unexpected rejection."));
        host.Update("に", 1);
        host.Commit("日本😀");
        host.Reset();
        Assert.Equal("日本😀", Assert.Single(events.Where(item => !item.IsComposing)).Text);
        Assert.Null(events[^1].OriginatingKeyId);
    }

    [Fact]
    public void SupplementaryCharactersRepeatAsWholeScalars()
    {
        List<TextInputEvent> events = [];
        var host = new TextCompositionHost(events.Add, () => Assert.Fail("Unexpected rejection."));
        host.Character('\ud83d', 3);
        Assert.Empty(events);
        host.Character('\ude00', 3);
        Assert.Equal("😀😀😀", Assert.Single(events).Text);
    }

    [Fact]
    public void FocusResetDropsAnIncompleteCharacter()
    {
        List<TextInputEvent> events = [];
        int rejected = 0;
        var host = new TextCompositionHost(events.Add, () => rejected++);
        host.Character('\ud83d', 1);
        host.Reset();
        host.Character('\ude00', 1);
        Assert.Empty(events);
        Assert.Equal(1, rejected);
    }

    [Fact]
    public void MalformedOrOversizedCompositionIsRejected()
    {
        List<TextInputEvent> events = [];
        int rejected = 0;
        var host = new TextCompositionHost(events.Add, () => rejected++);
        host.Update("😀", 1);
        host.Commit(new string('a', 4097));
        host.Commit("\ud83d");
        host.Character('a', 65);
        Assert.Empty(events);
        Assert.Equal(4, rejected);
    }
}

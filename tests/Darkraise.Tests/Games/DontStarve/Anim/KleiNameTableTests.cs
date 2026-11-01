namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class KleiNameTableTests
{
    [Fact]
    public void Remove_DropsEveryEntryOfTheHash_AndKeepsTheRest()
    {
        var table = new KleiNameTable();
        uint arm = table.Add("arm"),
            head = table.Add("head");
        table.AddRaw(arm, "ARM");

        Assert.True(table.Remove(arm));

        Assert.False(table.TryGetName(arm, out _));
        Assert.Equal(new[] { new KeyValuePair<uint, string>(head, "head") }, table.Entries);
        Assert.False(table.Remove(arm));
        Assert.True(table.Present);
        table.Add("arm");
        Assert.True(table.TryGetName(arm, out string name));
        Assert.Equal("arm", name);
    }

    [Fact]
    public void Remove_OnAnAbsentTable_LeavesItAbsent()
    {
        var table = new KleiNameTable { Present = false };
        Assert.False(table.Remove(5));
        Assert.False(table.Present);
    }
}

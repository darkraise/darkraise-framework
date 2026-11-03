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
    public void Restore_ReplacesEveryEntryAndThePresentFlag_ExactlyAsGiven()
    {
        var table = new KleiNameTable();
        uint arm = table.Add("arm");
        table.Add("head");
        table.AddRaw(arm, "ARM");
        var snapshot = table.Entries.ToArray();
        table.Remove(arm);
        table.Add("leg");
        table.Present = false;

        table.Restore(snapshot, present: true);

        Assert.Equal(snapshot, table.Entries);
        Assert.True(table.Present);
        Assert.True(table.TryGetName(arm, out string first));
        Assert.Equal("arm", first);
        Assert.False(table.TryGetName(KleiHash.Of("leg"), out _));
    }

    [Fact]
    public void Remove_OnAnAbsentTable_LeavesItAbsent()
    {
        var table = new KleiNameTable { Present = false };
        Assert.False(table.Remove(5));
        Assert.False(table.Present);
    }
}

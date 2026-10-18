namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Tabs;

public class TabCollectionTests
{
    [Fact]
    public void Add_RaisesItemAdded_AndIncreasesCount()
    {
        var coll = new TabCollection();
        TabItem? added = null;
        coll.ItemAdded += item => added = item;

        var tab = new TabItem("A");
        coll.Add(tab);

        Assert.Single(coll);
        // Assert.Single counts through the enumerator; the Count property is a separate member.
        int count = coll.Count;
        Assert.Equal(1, count);
        Assert.Same(tab, added);
        Assert.Same(tab, coll[0]);
    }

    [Fact]
    public void RemoveAt_RaisesItemRemoved_WithCorrectIndex()
    {
        var coll = new TabCollection();
        var a = new TabItem("A");
        var b = new TabItem("B");
        coll.Add(a);
        coll.Add(b);

        TabItem? removed = null;
        int removedIndex = -1;
        coll.ItemRemoved += (item, idx) =>
        {
            removed = item;
            removedIndex = idx;
        };

        coll.RemoveAt(0);

        Assert.Single(coll);
        int count = coll.Count;
        Assert.Equal(1, count);
        Assert.Same(a, removed);
        Assert.Equal(0, removedIndex);
        Assert.Same(b, coll[0]);
    }

    [Fact]
    public void Move_RaisesItemMoved_AndReorders()
    {
        var coll = new TabCollection();
        var a = new TabItem("A");
        var b = new TabItem("B");
        var c = new TabItem("C");
        coll.Add(a);
        coll.Add(b);
        coll.Add(c);

        TabItem? moved = null;
        int fromIdx = -1,
            toIdx = -1;
        coll.ItemMoved += (item, from, to) =>
        {
            moved = item;
            fromIdx = from;
            toIdx = to;
        };

        coll.Move(0, 2);

        Assert.Same(a, moved);
        Assert.Equal(0, fromIdx);
        Assert.Equal(2, toIdx);
        Assert.Same(b, coll[0]);
        Assert.Same(c, coll[1]);
        Assert.Same(a, coll[2]);
    }

    [Fact]
    public void Move_SameIndex_DoesNotRaiseEvent()
    {
        var coll = new TabCollection();
        coll.Add(new TabItem("A"));
        coll.Add(new TabItem("B"));

        int raised = 0;
        coll.ItemMoved += (_, _, _) => raised++;

        coll.Move(0, 0);

        Assert.Equal(0, raised);
    }
}

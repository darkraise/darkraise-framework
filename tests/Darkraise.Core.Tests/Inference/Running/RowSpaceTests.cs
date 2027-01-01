using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class RowSpaceTests
{
    [Fact]
    public void Rows_go_where_others_were_given_back()
    {
        RowSpace space = new(10);
        Assert.Equal(0, space.Take(4));
        Assert.Equal(4, space.Take(3));
        Assert.Equal(-1, space.Take(4));
        Assert.Equal(7, space.Take(3));
        Assert.Equal(-1, space.Take(1));

        space.Free(4);
        Assert.Equal(-1, space.Take(4));
        Assert.Equal(4, space.Take(2));
        space.Free(7);
        Assert.Equal(6, space.Take(4));
        space.Free(0);
        Assert.Equal(-1, space.Take(5));
        Assert.Equal(0, space.Take(4));
    }

    [Fact]
    public void No_rows_are_given_twice()
    {
        const int rows = 200;
        RowSpace space = new(rows);
        Random random = new(5);
        List<(int First, int Count)> taken = [];
        for (int i = 0; i < 2000; i++)
        {
            int count = random.Next(1, 40),
                first = space.Take(count);
            bool[] used = new bool[rows];
            foreach ((int start, int length) in taken)
                used.AsSpan(start, length).Fill(true);
            int gap = Enumerable.Range(0, rows - count + 1).FirstOrDefault(row => !used.AsSpan(row, count).Contains(true), -1);

            Assert.Equal(gap, first);
            if (first >= 0)
                taken.Add((first, count));
            if (first < 0 || random.Next(3) == 0)
            {
                int place = random.Next(taken.Count);
                space.Free(taken[place].First);
                taken.RemoveAt(place);
            }
        }
    }
}

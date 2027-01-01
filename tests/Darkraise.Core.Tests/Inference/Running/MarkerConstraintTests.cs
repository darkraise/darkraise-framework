using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class MarkerConstraintTests
{
    private const int End = 0;

    // Columns 1 and 2 are words, 3 to 5 tags, 6 to 8 values.
    private static readonly MarkerConstraint Constraint = new([3, 4, 5, 6, 7, 8], End);

    [Fact]
    public void Only_open_markers_are_left_and_tags_in_their_order()
    {
        OpenMarkers open = new([7, 6], [4, 3], 0);

        Assert.Equal([1, 2, 4, 6, 7], Allowed(open));
        Assert.Equal([1, 2, 3, 6, 7], Allowed(open.After(4)));
        Assert.Equal([1, 2, 3, 6], Allowed(open.After(4).After(7)));
        Assert.Equal([1, 2, 4, 6, 7], Allowed(open.After(3)));
        Assert.Equal([1, 2, 6], Allowed(open.After(7).After(4).After(3).After(2)));
    }

    [Fact]
    public void The_end_is_allowed_when_every_marker_is_written()
    {
        OpenMarkers done = new OpenMarkers([6], [3], 0).After(3).After(6);

        Assert.True(done.IsEmpty);
        Assert.Equal([0, 1, 2], Allowed(done));
        Assert.Equal([0, 1, 2], Allowed(OpenMarkers.None));
    }

    [Fact]
    public void Where_a_translation_would_end_only_open_markers_are_left()
    {
        float[] logits = [9, 5, 6, 20, 20, 3, 4, 8, 20];
        Apply(logits, new([7, 6], [5], 0));
        Assert.Equal([5, 6, 7], Finite(logits));
        Assert.Equal((3f, 4f, 8f), (logits[5], logits[6], logits[7]));

        // A marker that is wanted more than the end is no reason to take the words away.
        logits = [9, 5, 6, 20, 20, 3, 4, 10, 20];
        Apply(logits, new([7, 6], [5], 0));
        Assert.Equal([1, 2, 5, 6, 7], Finite(logits));
    }

    [Fact]
    public void A_third_equal_group_is_banned()
    {
        Assert.Equal([], Banned(4));
        Assert.Equal([], Banned(4, 5));
        Assert.Equal([4], Banned(5, 4, 4));
        Assert.Equal([], Banned(4, 5, 4, 5));
        Assert.Equal([5], Banned(4, 5, 4, 5, 4));
        Assert.Equal([], Banned(4, 5, 4, 6, 4));
        // Both a group of one and one of three would come a third time.
        Assert.Equal([1, 2], Banned(1, 1, 2, 1, 1, 2, 1, 1));

        int[] group = [.. Enumerable.Range(20, 16)];
        Assert.Equal([35], Banned([.. group, .. group, .. group[..15]]));
        Assert.Equal([], Banned([.. group, .. group, .. group[..14]]));
        int[] tooLong = [.. Enumerable.Range(20, 17)];
        Assert.Equal([], Banned([.. tooLong, .. tooLong, .. tooLong[..16]]));
    }

    private static int[] Allowed(OpenMarkers open)
    {
        float[] logits = [1, 2, 3, 4, 5, 6, 7, 8, 9];
        Apply(logits, open);
        return Finite(logits);
    }

    private static void Apply(float[] logits, OpenMarkers open)
    {
        LogitRow row = new(logits);
        Constraint.Apply(ref row, open);
    }

    private static int[] Finite(float[] logits) => [.. Enumerable.Range(0, logits.Length).Where(i => float.IsFinite(logits[i]))];

    private static int[] Banned(params int[] written)
    {
        Written last = new(null, -1);
        foreach (int column in written)
            last = new Written(last, column);
        float[] logits = new float[40];
        RepetitionBan.Apply(new LogitRow(logits), last, written.Length);
        return [.. Enumerable.Range(0, logits.Length).Where(i => !float.IsFinite(logits[i]))];
    }
}

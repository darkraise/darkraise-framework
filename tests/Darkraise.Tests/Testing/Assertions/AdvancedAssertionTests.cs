using System.Text.RegularExpressions;
using Checks = Darkraise.Testing.PropertyCheck;
using D = Darkraise.Testing.Assert;
using Failure = Darkraise.Testing.AssertionFailedException;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

public sealed class AdvancedAssertionTests
{
    [Fact]
    public void Sets_use_membership_in_both_directions_and_collection_literals_stay_ordered()
    {
        HashSet<int> hash = [2, 1];
        SortedSet<int> sorted = [1, 2];
        D.Equal(hash, sorted);
        D.Equal(sorted, hash);
        D.Equal((IReadOnlySet<int>)hash, sorted);
        D.Equal((ISet<int>)hash, sorted);
        X.Throws<Failure>(() => D.NotEqual(hash, sorted));
        X.Throws<Failure>(() => D.NotEqual((IReadOnlySet<int>)hash, sorted));
        X.Throws<Failure>(() => D.Equal([1, 2], [2, 1]));
        D.NotEqual(hash, new HashSet<int> { 2, 3 });
        D.Equal((HashSet<int>?)null, null);
        X.Throws<Failure>(() => D.NotEqual((HashSet<int>?)null, null));
        X.Throws<Failure>(() => D.Equal(hash, null));
        D.NotEqual(hash, null);
    }

    [Fact]
    public void Membership_and_subset_direction_match_xunit()
    {
        HashSet<string> ignoreCase = new(StringComparer.OrdinalIgnoreCase) { "a" };
        HashSet<string> upper = ["A"];
        HashSet<string> both = ["a", "A"];
        foreach (
            (HashSet<string> left, HashSet<string> right) in new[]
            {
                (ignoreCase, upper),
                (upper, ignoreCase),
                (ignoreCase, both),
                (both, upper),
                (upper, both),
            }
        )
        {
            Same(() => X.Equal(left, right), () => D.Equal(left, right));
            Same(() => X.NotEqual(left, right), () => D.NotEqual(left, right));
            Same(() => X.Subset(left, right), () => D.Subset(left, right));
        }
        Same(() => X.Subset(ignoreCase, null), () => D.Subset(ignoreCase, null));
    }

    [Fact]
    public void Runtime_type_checks_and_regex_options_match_xunit()
    {
        Regex pattern = new("bad", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (string? value in new[] { null, "good", "BAD" })
            Same(() => X.DoesNotMatch(pattern, value), () => D.DoesNotMatch(pattern, value));
        foreach (object? value in new object?[] { null, "test", new ArgumentException(), new ArgumentNullException("p") })
        {
            Type expected = typeof(ArgumentException);
            Same(() => X.IsType(expected, value), () => D.IsType(expected, value));
            Same(() => X.IsNotAssignableFrom<ArgumentException>(value), () => D.IsNotAssignableFrom<ArgumentException>(value));
            foreach (bool exact in new[] { true, false })
                Same(() => X.IsNotType<ArgumentException>(value, exact), () => D.IsNotType<ArgumentException>(value, exact));
        }
    }

    private static void Same(Action baseline, Action framework) =>
        X.Equal(Differential.Outcome(baseline), Differential.Outcome(framework));

    [Fact]
    public async Task Multiple_rethrows_a_single_error_after_all_checks_run_like_xunit()
    {
        InvalidOperationException error = new("only failure");
        int visited = 0;
        X.Same(error, X.Throws<InvalidOperationException>(() => X.Multiple(() => throw error, () => visited++)));
        X.Same(error, X.Throws<InvalidOperationException>(() => D.Multiple(() => throw error, () => visited++)));
        Func<Task>[] checks =
        [
            () => Task.FromException(error),
            () =>
            {
                visited++;
                return Task.CompletedTask;
            },
        ];
        X.Same(error, await X.ThrowsAsync<InvalidOperationException>(() => X.MultipleAsync(checks)));
        X.Same(error, await X.ThrowsAsync<InvalidOperationException>(() => D.MultipleAsync(checks)));
        X.Equal(4, visited);
    }

    [Fact]
    public async Task Multiple_retains_prior_failures_and_propagates_cancellation()
    {
        D.Multiple(() => D.True(true), () => D.Equal(1, 1));
        X.Throws<Darkraise.Testing.SkipException>(() => D.Multiple(() => D.Skip("offline")));
        var failure = X.Throws<Failure>(() => D.Multiple(() => D.Fail("first"), () => D.Skip("offline")));
        X.Contains("first", failure.Message, StringComparison.Ordinal);
        var errors = await X.ThrowsAsync<Failure>(() =>
            D.MultipleAsync(
                async () =>
                {
                    await Task.Yield();
                    D.Fail("before");
                },
                () => Task.FromException(new InvalidOperationException("after"))
            )
        );
        X.Contains("before", errors.Message, StringComparison.Ordinal);
        X.Contains("after", errors.Message, StringComparison.Ordinal);
        await X.ThrowsAsync<OperationCanceledException>(() => D.MultipleAsync(() => throw new OperationCanceledException()));
    }

    [Fact]
    public async Task Async_collections_keep_indices_and_detect_too_many_and_too_few_items()
    {
        static async IAsyncEnumerable<int> Items()
        {
            yield return 4;
            await Task.Yield();
            yield return 5;
        }

        List<int> visited = [];
        var errors = await X.ThrowsAsync<Failure>(() =>
            D.AllAsync(
                Items(),
                async (item, index) =>
                {
                    await Task.Yield();
                    visited.Add(item + index);
                    D.Fail("bad " + item);
                }
            )
        );
        X.Equal([4, 6], visited);
        X.Contains("[0]", errors.Message, StringComparison.Ordinal);
        X.Contains("[1]", errors.Message, StringComparison.Ordinal);
        X.Contains("bad 4", errors.Message, StringComparison.Ordinal);
        X.Contains("bad 5", errors.Message, StringComparison.Ordinal);
        await D.CollectionAsync(
            Items(),
            i =>
            {
                D.Equal(4, i);
                return Task.CompletedTask;
            },
            i =>
            {
                D.Equal(5, i);
                return Task.CompletedTask;
            }
        );
        await X.ThrowsAsync<Failure>(() => D.CollectionAsync(Items(), _ => Task.CompletedTask));
        await X.ThrowsAsync<Failure>(() => D.CollectionAsync(Array.Empty<int>(), _ => Task.CompletedTask));
        await X.ThrowsAsync<Failure>(() => D.AllAsync(Array.Empty<int>(), _ => Task.CompletedTask, throwIfEmpty: true));
        await X.ThrowsAsync<Darkraise.Testing.SkipException>(() =>
            D.AllAsync(Items(), _ => throw new Darkraise.Testing.SkipException("offline"))
        );
    }

    [Fact]
    public void Property_examples_replay_and_shrink_to_a_failing_case()
    {
        List<int> first = [],
            second = [];
        Checks.Check(r => r.Next(), first.Add, seed: 22, iterations: 6);
        Checks.Check(r => r.Next(), second.Add, seed: 22, iterations: 6);
        X.Equal(6, first.Count);
        X.Equal(first, second);
        var failure = X.Throws<Failure>(() => Checks.Check(_ => 80, n => D.True(n < 10), seed: 37, shrink: n => [n / 2]));
        X.Contains("seed 37", failure.Message, StringComparison.Ordinal);
        X.Contains("input 10", failure.Message, StringComparison.Ordinal);
        var generation = X.Throws<Failure>(() =>
            Checks.Check<int>(_ => throw new InvalidOperationException("generation failed"), _ => D.Fail(), seed: 83)
        );
        X.Contains("seed 83", generation.Message, StringComparison.Ordinal);
        X.Contains("generation failed", generation.Message, StringComparison.Ordinal);
        X.Throws<Darkraise.Testing.SkipException>(() => Checks.Check(_ => 1, _ => D.Skip("skip")));
    }

    [Fact]
    public void Shrinking_cannot_replace_a_failure_with_a_skip_or_a_different_exception()
    {
        var failure = X.Throws<Failure>(() => Checks.Check(_ => 10, Check, seed: 91, shrink: n => n == 10 ? [0, 1, 2] : []));
        X.Contains("input 2", failure.Message, StringComparison.Ordinal);
        var broken = X.Throws<Failure>(() =>
            Checks.Check(_ => 10, Check, seed: 91, shrink: _ => throw new Darkraise.Testing.SkipException("broken"))
        );
        X.Contains("original failure", broken.Message, StringComparison.Ordinal);
        X.Contains("seed 91", broken.Message, StringComparison.Ordinal);
        X.Contains("input 10", broken.Message, StringComparison.Ordinal);
        X.Contains("broken", broken.Message, StringComparison.Ordinal);

        static void Check(int value)
        {
            D.SkipWhen(value == 0, "outside the domain");
            if (value == 1)
                throw new InvalidOperationException("different failure");
            D.Fail("original failure");
        }
    }

    [Fact]
    public void Snapshot_limits_large_single_line_diffs_to_the_text_around_the_difference()
    {
        string prefix = new('a', 100_000);
        string suffix = new('b', 100_000);
        var mismatch = X.Throws<Failure>(() => D.Snapshot(prefix + "first" + suffix, prefix + "second" + suffix));
        X.Contains("column 100001", mismatch.Message, StringComparison.Ordinal);
        X.Contains("first", mismatch.Message, StringComparison.Ordinal);
        X.Contains("second", mismatch.Message, StringComparison.Ordinal);
        X.True(mismatch.Message.Length < 1_000);
    }

    [Fact]
    public void Text_snapshots_name_the_first_difference_and_never_change_the_file()
    {
        string path = Path.GetTempFileName();
        try
        {
            const string expected = "one\r\ntwo\r\n";
            File.WriteAllText(path, expected);
            D.SnapshotFile(path, "one\ntwo\n");
            var mismatch = X.Throws<Failure>(() => D.SnapshotFile(path, "one\ntoo\n"));
            X.Contains("line 2", mismatch.Message, StringComparison.Ordinal);
            X.Contains("column 2", mismatch.Message, StringComparison.Ordinal);
            X.Contains("two", mismatch.Message, StringComparison.Ordinal);
            X.Contains("too", mismatch.Message, StringComparison.Ordinal);
            X.Contains(path, mismatch.Message, StringComparison.Ordinal);
            X.Equal(expected, File.ReadAllText(path));
            var missingNewline = X.Throws<Failure>(() => D.Snapshot("end", "end\n"));
            X.Contains("column 4", missingNewline.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
        X.Throws<Failure>(() => D.SnapshotFile(path, "new"));
        X.False(File.Exists(path));
    }
}

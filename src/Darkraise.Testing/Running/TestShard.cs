using System.Globalization;
using System.Text;

namespace Darkraise.Testing.Running;

/// <summary>
/// Splits a run into shards that keep classes and collections together: a case's shard depends only on its first
/// resource, else its group, else its identifier.
/// </summary>
public static class TestShard
{
    private const int MaximumCount = 64;

    private const uint OffsetBasis = 2166136261;
    private const uint Prime = 16777619;

    /// <summary>The shard a case belongs to.</summary>
    /// <param name="testCase">The case.</param>
    /// <param name="count">The number of shards, 1 or more.</param>
    /// <returns>The shard, from 1 to <paramref name="count"/>: the 32-bit FNV-1a hash of the case's key, modulo the count, plus 1.</returns>
    public static int Of(TestCase testCase, int count)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        string key =
            !testCase.MethodResourcesOnly && testCase.Resources.Count > 0 ? testCase.Resources[0] : testCase.Group ?? testCase.Id;
        uint hash = OffsetBasis;
        foreach (byte value in Encoding.UTF8.GetBytes(key))
            hash = unchecked((hash ^ value) * Prime);
        return (int)(hash % (uint)count) + 1;
    }

    /// <summary>Parses a shard written as <c>I/N</c>, with 1 &lt;= I &lt;= N &lt;= 64 in invariant digits.</summary>
    /// <param name="text">The text.</param>
    /// <param name="index">The shard, from 1 to <paramref name="count"/>; 0 when the text does not parse.</param>
    /// <param name="count">The number of shards; 0 when the text does not parse.</param>
    /// <returns>Whether the text is a valid shard.</returns>
    public static bool TryParse(string text, out int index, out int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        int slash = text.IndexOf('/', StringComparison.Ordinal);
        if (
            slash > 0
            && int.TryParse(text.AsSpan(0, slash), NumberStyles.None, CultureInfo.InvariantCulture, out index)
            && int.TryParse(text.AsSpan(slash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out count)
            && index >= 1
            && index <= count
            && count <= MaximumCount
        )
            return true;
        index = 0;
        count = 0;
        return false;
    }
}

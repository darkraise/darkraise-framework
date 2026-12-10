namespace Darkraise.Win32UI.Scenes;

internal static class SceneStatistics
{
    internal static double Median(IReadOnlyList<double> values)
    {
        double[] sorted = Sorted(values);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    internal static double Percentile(IReadOnlyList<double> values, int percentile)
    {
        double[] sorted = Sorted(values);
        int rank = Math.Max(1, (percentile * sorted.Length + 99) / 100);
        return sorted[rank - 1];
    }

    private static double[] Sorted(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            throw new ArgumentException("At least one value is needed.", nameof(values));
        double[] sorted = [.. values];
        Array.Sort(sorted);
        return sorted;
    }
}

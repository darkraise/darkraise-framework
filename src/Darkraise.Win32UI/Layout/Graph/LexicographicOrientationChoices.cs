namespace Darkraise.Win32UI.Layout.Graph;

internal static class LexicographicOrientationChoices
{
    internal static int Compare(IReadOnlyList<int> first, IReadOnlyList<int> second)
    {
        for (int index = 0; index < Math.Min(first.Count, second.Count); index++)
        {
            int compare = first[index].CompareTo(second[index]);
            if (compare != 0)
                return compare;
        }
        return first.Count.CompareTo(second.Count);
    }
}

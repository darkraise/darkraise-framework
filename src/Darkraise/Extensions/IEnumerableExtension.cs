using System.Collections;

namespace Darkraise.Extensions;

public static class IEnumerableExtension
{
    public static bool IsNullOrEmpty(this IEnumerable? value)
    {
        if (value == null)
            return true;
        if (value is string s)
            return s.Length == 0;

        var enumerator = value.GetEnumerator();
        try
        {
            return !enumerator.MoveNext();
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
    }
}

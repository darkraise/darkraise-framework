using System.Collections;

namespace Darkraise.Extensions;

public static class IEnumerableExtension
{
    public static bool IsNullOrEmpty(this IEnumerable value)
    {
        return value == null || (value is string @string && @string.Trim() == "") || !value.GetEnumerator().MoveNext();
    }
}

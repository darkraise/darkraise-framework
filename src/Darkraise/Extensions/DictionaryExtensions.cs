using System;
using System.Collections.Generic;
using System.Linq;

namespace Darkraise.Extensions;

public static class DictionaryExtensions
{
    public static string ToQueryString(this IDictionary<string, string> queryParams)
    {
        return queryParams == null || queryParams.Count == 0
            ? string.Empty
            : string.Join('&', queryParams.Select(kvp =>
                $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}"));
    }
}

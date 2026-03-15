using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.Helpers;

public static class UuidHelpers
{
    public static bool IsUuid(this string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        return Guid.TryParse(value, out _);
    }
}

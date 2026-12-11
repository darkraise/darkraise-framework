using System;
using System.Reflection;

namespace Darkraise.Extensions;

public static class ObjectExtensions
{
    public static bool IsPrimitiveType(this object value)
    {
        return value != null && value.GetType().IsPrimitiveType();
    }

    public static bool IsPrimitiveType(this Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        return type == typeof(string) || type == typeof(DateTime) || type.GetTypeInfo().IsPrimitive;
    }
}

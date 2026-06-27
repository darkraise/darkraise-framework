using System;
using System.Diagnostics.CodeAnalysis;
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

    [RequiresUnreferencedCode(
        "Resolves properties by name via reflection over the runtime type, which cannot be statically analyzed for trimming."
    )]
    public static object? GetPropertyValue(this object value, string path, string pathDelimiter = ":")
    {
        var props = path.Split(pathDelimiter);
        var currentValue = value;
        for (int i = 0; i < props.Length; i++)
        {
            currentValue = currentValue?.GetType()?.GetProperty(props[i])?.GetValue(currentValue, null);
        }

        return currentValue;
    }

    [RequiresUnreferencedCode(
        "Resolves properties by name via reflection over the runtime type, which cannot be statically analyzed for trimming."
    )]
    public static void SetPropertyValue(this object value, string path, object propertyValue, string pathDelimiter = ":")
    {
        var props = path.Split(pathDelimiter);
        var currentValue = value;
        for (int i = 0; i < props.Length - 1; i++)
        {
            currentValue = currentValue?.GetType()?.GetProperty(props[i])?.GetValue(currentValue, null);
        }
        if (currentValue == null)
        {
            return;
        }

        currentValue.GetType()?.GetProperty(props[^1])?.SetValue(currentValue, propertyValue);
    }
}

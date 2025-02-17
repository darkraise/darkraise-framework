using System;

namespace Darkraise.Extensions;

public static class TypeExtensions
{
    private static Type Type_Int32 { get; } = typeof(int);
    private static Type Type_String { get; } = typeof(string);
    private static Type Type_Boolean { get; } = typeof(bool);

    public static bool IsInt32(this Type type)
    {
        return type == Type_Int32;
    }

    public static bool IsString(this Type type)
    {
        return type == Type_String;
    }

    public static bool IsBoolean(this Type type)
    {
        return type == Type_Boolean;
    }
}

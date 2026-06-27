using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;

namespace Darkraise.Extensions;

public static class GenericExtensions
{
    public static bool In<T>(this T item, params T[] collection)
    {
        return collection.Contains(item);
    }

    public static bool In<T>(this T item, IEnumerable<T> collection)
    {
        return collection.Contains(item);
    }

    public static string GetDescription(this Enum value)
    {
        var fi = value.GetType().GetField(value.ToString());
        return fi == null ? string.Empty
            : fi.GetCustomAttributes(typeof(DescriptionAttribute), false) is DescriptionAttribute[] attributes
            && attributes.Length != 0
                ? attributes.First().Description
            : value.ToString();
    }

    public static string GetDescription<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T,
        TProperty
    >(this T obj, Expression<Func<T, TProperty>> property)
        where T : class
    {
        var fi = typeof(T).GetProperty(property.GetMemberInfo().Name);
        return fi == null ? string.Empty
            : fi.GetCustomAttributes(typeof(DescriptionAttribute), false) is DescriptionAttribute[] attributes
            && attributes.Length != 0
                ? attributes.First().Description
            : obj.ToString() ?? string.Empty;
    }

    public static T ReplaceDefaultBy<T>(this T value, T replacedValue)
    {
        if (value == null)
        {
            return replacedValue;
        }

        T? def = default;

        return Equals(value, def) ? replacedValue : value;
    }

    public static void Update<T>(this T newObj, T oldObj, Action<T, T> applyUpdates)
    {
        applyUpdates(oldObj, newObj);
    }
}

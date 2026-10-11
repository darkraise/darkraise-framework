using System.Diagnostics;
using System.Globalization;

namespace Darkraise.Win32UI.AutomationApp.Extensions;

public static class ConstructorParamExtensions
{
    public static object? ToParamValue(this IConstructorParam param)
    {
        if (param.Type == typeof(int) || param.Type == typeof(int?))
        {
            return Convert.ToInt32(param.Value, CultureInfo.InvariantCulture);
        }

        if (param.Type == typeof(string))
        {
            return param.Value!;
        }

        if (param.Type == typeof(bool) || param.Type == typeof(bool?))
        {
            return Convert.ToBoolean(param.Value);
        }

        if (!string.IsNullOrEmpty(param.Value) && param.Type != null)
        {
            var enumType = param.Type.IsEnum ? param.Type : Nullable.GetUnderlyingType(param.Type);
            if (enumType == null)
            {
                return null;
            }

            try
            {
                return Enum.Parse(enumType, param.Value);
            }
            catch
            {
                Trace.WriteLine($"Failed to parse value '{param.Value}' for type '{enumType.FullName}'");
            }
        }

        return null;
    }
}

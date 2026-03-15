using System.ComponentModel;
using System.Reflection;
using Darkraise.AutomationApp.Attributes;

namespace Darkraise.AutomationApp.Script;

public static class ScriptScanner
{
    private const string SCRIPT_NAME_FIELD = "SCRIPT_NAME";

    public static IEnumerable<ScriptDefinition> ScanForScripts(params Assembly[] assemblies)
    {
        var interfaceType = typeof(IScript);
        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.IsClass && !type.IsAbstract && interfaceType.IsAssignableFrom(type))
                {
                    yield return FromType(type);
                }
            }
        }
    }

    private static ScriptDefinition FromType(Type scriptType)
    {
        var nameConst = scriptType.GetField(
            SCRIPT_NAME_FIELD,
            BindingFlags.Static | BindingFlags.NonPublic
        );
        var constructors = scriptType.GetConstructors();
        var constructor = constructors.FirstOrDefault(c => c.GetParameters().Length != 0);
        var constructorParams = constructor?.GetParameters();
        var groupAttribute = scriptType.GetCustomAttribute<ScriptGroupAttribute>();

        return new ScriptDefinition
        {
            Group = groupAttribute?.GroupName ?? "Common",
            Name = nameConst?.GetRawConstantValue()?.ToString() ?? scriptType.Name,
            ScriptType = scriptType,
            DefaultConstructorParams = constructorParams?.Select(FromParameterInfo).ToList() ?? [],
        };
    }

    private static ScriptConstructorParam FromParameterInfo(ParameterInfo parameterInfo)
    {
        var displayNameAttribute = parameterInfo.GetCustomAttribute<ParamDisplayNameAttribute>();
        var name = parameterInfo.Name ?? string.Empty;
        var isEnum = parameterInfo.ParameterType.IsEnum;
        var isRequired = !parameterInfo.IsOptional && !parameterInfo.HasDefaultValue;
        var parameterType = parameterInfo.ParameterType;

        if (
            parameterInfo.ParameterType.IsGenericType
            && parameterInfo.ParameterType.GetGenericTypeDefinition() == typeof(Nullable<>)
        )
        {
            isRequired = false;
            parameterType = parameterInfo.ParameterType.GetGenericArguments()[0];
            if (parameterType.IsEnum)
            {
                isEnum = true;
            }
        }

        return new ScriptConstructorParam
        {
            Name = name,
            DisplayName = displayNameAttribute?.DisplayName ?? name,
            Value = parameterInfo.DefaultValue?.ToString(),
            IsRequired = isRequired,
            IsEnum = isEnum,
            EnumSelection = isEnum ? GetEnumValues(parameterType) : [],
            Type = parameterInfo.ParameterType,
        };
    }

    private static List<KeyValuePair<string, string>> GetEnumValues(Type enumType)
    {
        var members = enumType.GetMembers(BindingFlags.Public | BindingFlags.Static);
        return
        [
            .. members.Select(member =>
            {
                var descAttribute = member.GetCustomAttribute<DescriptionAttribute>();
                return new KeyValuePair<string, string>(
                    member.Name,
                    descAttribute?.Description ?? member.Name
                );
            }),
        ];
    }
}

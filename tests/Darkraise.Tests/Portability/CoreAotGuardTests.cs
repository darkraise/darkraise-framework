using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.DependencyInjection;

namespace Darkraise.Tests.Portability;

public class CoreAotGuardTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static IEnumerable<(string Owner, MemberInfo? Member, CustomAttributeData Attribute)> CoreAttributes() =>
        typeof(ServiceContainer)
            .Assembly.CustomAttributes.Select(a => ("assembly", (MemberInfo?)null, a))
            .Concat(typeof(ServiceContainer).Module.CustomAttributes.Select(a => ("module", (MemberInfo?)null, a)))
            .Concat(
                typeof(ServiceContainer)
                    .Assembly.GetTypes()
                    .SelectMany(type =>
                        type.CustomAttributes.Select(a => (type.FullName ?? type.Name, (MemberInfo?)type, a))
                            .Concat(
                                type.GetMethods(Declared)
                                    .Cast<MemberInfo>()
                                    .Concat(type.GetConstructors(Declared))
                                    .Concat(type.GetProperties(Declared))
                                    .Concat(type.GetFields(Declared))
                                    .SelectMany(member =>
                                        member.CustomAttributes.Select(a =>
                                            ($"{type.FullName}.{member.Name}", (MemberInfo?)member, a)
                                        )
                                    )
                            )
                    )
            );

    [Fact]
    public void Core_has_no_reflection_marks()
    {
        string[] marked = CoreAttributes()
            .Where(entry =>
                entry.Attribute.AttributeType == typeof(RequiresUnreferencedCodeAttribute)
                || entry.Attribute.AttributeType == typeof(RequiresDynamicCodeAttribute)
            )
            .Select(entry => $"{entry.Owner} [{entry.Attribute.AttributeType.Name}]")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(marked.Length == 0, "Reflection marks in core:\n" + string.Join("\n", marked));
    }

    [Fact]
    public void Only_the_JSON_rule_suppresses_trim_or_AOT_warnings()
    {
        var suppressions = CoreAttributes()
            .Where(entry => entry.Attribute.AttributeType == typeof(UnconditionalSuppressMessageAttribute))
            .Select(entry => (entry.Owner, entry.Member, CheckId: (string)entry.Attribute.ConstructorArguments[1].Value!))
            .Where(entry =>
                entry.CheckId.StartsWith("IL2", StringComparison.Ordinal)
                || entry.CheckId.StartsWith("IL3", StringComparison.Ordinal)
            )
            .ToArray();

        string[] elsewhere = suppressions
            .Where(entry => !IsJsonRuleCreate(entry.Member))
            .Select(entry => $"{entry.Owner} [{entry.CheckId}]")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.True(
            elsewhere.Length == 0,
            "Trim or AOT suppressions outside JsonResolution.Create:\n" + string.Join("\n", elsewhere)
        );

        string[] checkIds = suppressions.Select(entry => entry.CheckId[..6]).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["IL2026", "IL3050"], checkIds);
    }

    private static bool IsJsonRuleCreate(MemberInfo? member) =>
        member is MethodInfo method
        && method.DeclaringType?.FullName == "Darkraise.Serialization.JsonResolution"
        && method.Name == "Create"
        && method.GetParameters().Length == 4;
}

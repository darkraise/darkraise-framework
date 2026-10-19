using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Win32UI.Automation.Elements;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

public class ElementsAotSafetyTests
{
    [Fact]
    public void TheElementsPublicApi_CarriesNoRequiresAttribute()
    {
        var offenders = typeof(UIElement)
            .Assembly.GetExportedTypes()
            .Where(type => type.Namespace == "Darkraise.Win32UI.Automation.Elements")
            .SelectMany(type =>
                type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Prepend(type)
            )
            .SelectMany(WithAccessors)
            .Where(member =>
                member.IsDefined(typeof(RequiresDynamicCodeAttribute), false)
                || member.IsDefined(typeof(RequiresUnreferencedCodeAttribute), false)
            )
            .Select(member => $"{member.DeclaringType?.Name}.{member.Name}")
            .ToArray();
        Assert.Empty(offenders);
    }

    [Fact]
    public void TheMsaaInterop_UsesNoBuiltInComInterop()
    {
        var imported = typeof(UIElement)
            .Assembly.GetTypes()
            .Where(type =>
                type.IsImport
                && type.Namespace is "Darkraise.Win32UI.Automation.Interop" or "Darkraise.Win32UI.Automation.Elements"
            )
            .Select(type => type.FullName)
            .ToArray();
        Assert.Empty(imported);
    }

    // A property's attributes sit on its accessors.
    static IEnumerable<MemberInfo> WithAccessors(MemberInfo member) =>
        member is PropertyInfo property ? property.GetAccessors().Prepend<MemberInfo>(property) : [member];
}

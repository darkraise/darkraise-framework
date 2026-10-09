using System.Reflection;
using Darkraise.DependencyInjection;

namespace Darkraise.Tests.Portability;

public class CorePortabilityTests
{
    [Fact]
    public void CoreAssembly_DeclaresNoPlatformInvokeMethods()
    {
        const BindingFlags everyMethod =
            BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;

        string[] offenders = typeof(ServiceContainer)
            .Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(everyMethod).Select(method => (type, method)))
            .Where(pair => (pair.method.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .Select(pair => $"{pair.type.FullName}.{pair.method.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "Core must stay portable; these methods call native code:\n" + string.Join("\n", offenders)
        );
    }
}

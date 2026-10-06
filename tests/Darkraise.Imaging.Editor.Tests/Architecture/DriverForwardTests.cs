using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Architecture;

// An extension driver takes the name of the internal member it forwards to (D-ED9), and inside the testing
// library the internal member binds first. If that member is renamed or removed, the forward binds to the
// driver itself and recurses until the stack overflows; this fact fails first.
public sealed class DriverForwardTests
{
    [Fact]
    public void EveryExtensionDriverNamesAnInternalMemberOfItsTarget()
    {
        var forwards = ExtensionMethods(typeof(EditorTestTheme).Assembly.GetExportedTypes());
        Assert.NotEmpty(forwards);
        Assert.NotEmpty(MissingTargets(ExtensionMethods([typeof(UnforwardedProbe)])));

        Assert.Empty(MissingTargets(forwards));
    }

    private static List<MethodInfo> ExtensionMethods(IEnumerable<Type> types) =>
        types
            .Where(t => t.IsAbstract && t.IsSealed)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.IsDefined(typeof(ExtensionAttribute), inherit: false))
            .ToList();

    private static List<string> MissingTargets(IEnumerable<MethodInfo> forwards) =>
        forwards
            .Where(m =>
                m.GetParameters()[0]
                    .ParameterType.GetMember(m.Name, BindingFlags.NonPublic | BindingFlags.Instance)
                    .Length == 0
            )
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToList();
}

internal static class UnforwardedProbe
{
    public static void NoSuchInternalMember(this CanvasControl canvas) => _ = canvas;
}

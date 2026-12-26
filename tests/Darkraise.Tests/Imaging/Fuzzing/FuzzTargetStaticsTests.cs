using System.Reflection;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// FuzzTargets.All initializes every target before SharpFuzz maps its trace memory, and instrumented code that runs
// before then ends the process: a target builds product objects in Run or in a nested type that only Run reaches.
public sealed class FuzzTargetStaticsTests
{
    [Fact]
    public void No_target_builds_a_product_object_in_its_static_initializer()
    {
        Assembly product = typeof(PixelBuffer).Assembly;
        string[] offenders =
        [
            .. typeof(FuzzTarget)
                .Assembly.GetTypes()
                .Where(type => !type.IsNested && type.GetProperties(Statics).Any(p => p.PropertyType == typeof(FuzzTarget)))
                .SelectMany(type => type.GetFields(Statics))
                .Where(field => !field.IsLiteral && (field.FieldType.GetElementType() ?? field.FieldType).Assembly == product)
                .Select(field => $"{field.DeclaringType!.Name}.{field.Name}"),
        ];

        Assert.Empty(offenders);
    }

    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
}

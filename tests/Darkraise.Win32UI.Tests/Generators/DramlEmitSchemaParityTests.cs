namespace Darkraise.Win32UI.Tests.Generators;

using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Generators;

public class DramlEmitSchemaParityTests
{
    [Fact]
    public void EverySchemaElement_ExistsInRuntimeRegistry_WithSameAttributesAndBindability()
    {
        foreach (var (name, spec) in DramlEmitSchema.Elements)
        {
            var runtime = DramlRegistry.Find(name);
            Assert.True(runtime is not null, $"schema element <{name}> missing from runtime DramlRegistry");
            foreach (var (attrName, attr) in spec.Attrs)
            {
                Assert.True(
                    runtime!.Setters.TryGetValue(attrName, out var setter),
                    $"schema attribute '{attrName}' on <{name}> missing from runtime registry"
                );
                Assert.True(
                    attr.Bindable == (setter!.ApplyValue is not null),
                    $"bindability mismatch for '{attrName}' on <{name}>: schema={attr.Bindable}, runtime={setter.ApplyValue is not null}"
                );
                Assert.True(
                    (attr.TwoWayEvent is not null) == (setter!.SubscribeChanged is not null),
                    $"two-way mismatch for '{attrName}' on <{name}>: schema TwoWayEvent={attr.TwoWayEvent is not null}, runtime SubscribeChanged={setter.SubscribeChanged is not null}"
                );
            }
        }
    }

    // The emitter's child loop gates raw `parent.Add(child)` on ElementSpec.Container, while the runtime
    // loader gates the same nesting on Element.AllowsChildren. When the two disagree, identical markup
    // silently takes different shapes on the two paths — compiled markup adding discs to a container that
    // never reads Children, for instance — with no diagnostic on either side.
    [Fact]
    public void SchemaContainerFlag_MatchesRuntimeAllowsChildren()
    {
        foreach (var (name, spec) in DramlEmitSchema.Elements)
        {
            var runtime = DramlRegistry.Find(name);
            Assert.True(runtime is not null, $"schema element <{name}> missing from runtime DramlRegistry");
            Assert.True(
                spec.Container == runtime!.AllowsChildren,
                $"container mismatch for <{name}>: schema ElementSpec.Container={spec.Container}, "
                    + $"runtime Element.AllowsChildren={runtime.AllowsChildren}"
            );
        }
    }

    [Fact]
    public void SchemaTypeNames_AndEnumTypes_ResolveInWin32UI()
    {
        var assembly = typeof(DramlRegistry).Assembly;
        foreach (var (name, spec) in DramlEmitSchema.Elements)
        {
            Assert.True(assembly.GetType(spec.TypeName) is not null, $"type '{spec.TypeName}' for <{name}> not found");
            foreach (var attr in spec.Attrs.Values)
            {
                if (attr.EnumType is null)
                    continue;
                // Nested types (Avatar.AvatarSize) use '+' in reflection names — try both forms.
                var resolved =
                    assembly.GetType(attr.EnumType) is not null || assembly.GetType(ReplaceLastDot(attr.EnumType)) is not null;
                Assert.True(resolved, $"enum type '{attr.EnumType}' on <{name}> not found");
            }
        }
    }

    private static string ReplaceLastDot(string typeName)
    {
        var index = typeName.LastIndexOf('.');
        return index < 0 ? typeName : string.Concat(typeName.AsSpan(0, index), "+", typeName.AsSpan(index + 1));
    }
}

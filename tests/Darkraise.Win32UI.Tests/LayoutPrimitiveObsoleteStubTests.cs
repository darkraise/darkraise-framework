namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Theming;

/// <summary>
/// G7: <see cref="StackPanel.Wrap"/> and <see cref="Grid.Responsive"/> are zero-reader, accepted-but-inert
/// stubs marked <c>[Obsolete]</c>. Accessing them here needs a local pragma — that the compiler emits
/// CS0618 for these members at all (confirmed by a full solution rebuild going from 386 to 380 warnings
/// once the demo-side fallout was fixed) is the compile-level proof the attributes are wired up; these
/// tests instead pin the runtime-observable half: the default value.
/// </summary>
[Collection("ThemeManager")]
public class LayoutPrimitiveObsoleteStubTests
{
    public LayoutPrimitiveObsoleteStubTests() => ThemeManager.Initialize();

#pragma warning disable CS0618 // intentional: pinning the default value of an obsolete-but-kept property
    // Grid.Responsive was a no-op stub awaiting a viewport hook. That hook shipped as the
    // container-query layer, and the property was removed in favour of the explicit
    // GridBuilder.ColsAt cascade. Its removal is asserted in LayoutPropertyRulesTests.

    [Fact]
    public void Stack_Wrap_DefaultsFalse()
    {
        var stack = new StackPanel();

        Assert.False(stack.Wrap);
    }
#pragma warning restore CS0618
}

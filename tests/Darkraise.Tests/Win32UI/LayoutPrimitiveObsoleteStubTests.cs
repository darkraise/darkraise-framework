namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Theming;

/// <summary>
/// G7: <see cref="Stack.Wrap"/> and <see cref="Grid.Responsive"/> are zero-reader, accepted-but-inert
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
    [Fact]
    public void Grid_Responsive_DefaultsFalse()
    {
        var grid = new Grid();

        Assert.False(grid.Responsive);
    }

    [Fact]
    public void Stack_Wrap_DefaultsFalse()
    {
        var stack = new Stack();

        Assert.False(stack.Wrap);
    }
#pragma warning restore CS0618
}

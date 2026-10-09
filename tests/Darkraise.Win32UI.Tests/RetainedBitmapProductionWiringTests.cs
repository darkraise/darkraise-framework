namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

public class RetainedBitmapProductionWiringTests
{
    [Fact]
    public void Constructor_HasNoDefaultForTheRenderTargetManager()
    {
        // Every construction site must state whether it has a render-target manager. While the argument
        // carried a default, nearly all of them silently inherited "no manager" and CreateRetainedBitmap
        // threw at runtime in every real window, which left the retained bitmap dead code. Reintroducing
        // the default would bring that back invisibly, so its absence is asserted, not merely intended.
        ConstructorInfo ctor = typeof(Direct2DDrawingContext).GetConstructors(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        )[0];

        ParameterInfo[] parameters = ctor.GetParameters();

        Assert.Equal("renderTargetManager", parameters[2].Name);
        Assert.False(
            parameters[2].HasDefaultValue,
            "renderTargetManager must have no default, so every call site states which case it is"
        );
    }

    [Fact]
    public void ContextWiredToAManager_AllocatesARetainedBitmap()
    {
        var manager = new D2DRenderTargetManager(IntPtr.Zero);
        RetainedBitmap? allocated = null;

        D2DOffscreenHarness.Render(64, ctx => allocated = ctx.CreateRetainedBitmap(32, 16), renderTargetManager: manager);

        Assert.NotNull(allocated);
        Assert.Equal(32, allocated!.Width);
        Assert.Equal(16, allocated.Height);
        allocated.Dispose();
    }

    [Fact]
    public void ContextWithoutAManager_StillRefusesToAllocate()
    {
        // The complement of the test above. Without this, a change that made CreateRetainedBitmap always
        // succeed — by quietly manufacturing a manager inside the context — would pass the wired test and
        // destroy the diagnostic that tells a backend it cannot do retained bitmaps.
        Assert.Throws<NotSupportedException>(() => D2DOffscreenHarness.Render(64, ctx => ctx.CreateRetainedBitmap(8, 8)));
    }
}

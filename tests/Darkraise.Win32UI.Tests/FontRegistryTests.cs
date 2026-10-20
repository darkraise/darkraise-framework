using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

public class FontRegistryTests
{
    [Fact]
    public void ResolveMonoFallback_LeavesOtherFamiliesUnchanged()
    {
        Assert.Equal("Segoe UI", FontRegistry.ResolveMonoFallback("Segoe UI"));
        Assert.Equal("Consolas", FontRegistry.ResolveMonoFallback("Consolas"));
    }

    [Fact]
    public void ResolveMonoFallback_CascadiaMono_ResolvesToItselfOrConsolas()
    {
        // Whichever the host has installed — never a third value, never empty.
        var resolved = FontRegistry.ResolveMonoFallback("Cascadia Mono");
        Assert.True(resolved is "Cascadia Mono" or "Consolas");
    }

    [Fact]
    public void ResolveMonoFallback_IsStableAcrossCalls()
    {
        var first = FontRegistry.ResolveMonoFallback("Cascadia Mono");
        var second = FontRegistry.ResolveMonoFallback("Cascadia Mono");
        Assert.Equal(first, second);
    }

    [Fact]
    public void MeasureText_WithFontFamilyMonoToken_ProducesNonZeroMetrics()
    {
        // End-to-end: CreateTextFormat must succeed whether Cascadia Mono is installed or the
        // resolver substitutes Consolas — never an HRESULT failure or a zero-size layout.
        var (width, height) = DWriteTextMeasurer.Instance.MeasureText("darkraise", "Cascadia Mono", 14f, fontStyle: 0);
        Assert.True(width > 0);
        Assert.True(height > 0);
    }

    // IsFamilyInstalled reads DirectWrite's system collection and its BOOL "exists" answer; these pin both
    // answers, which the cached mono fallback cannot show twice in one process.
    [Fact]
    public void IsFamilyInstalled_SegoeUi_IsTrue()
    {
        Assert.True(FontRegistry.IsFamilyInstalled("Segoe UI"));
    }

    [Fact]
    public void IsFamilyInstalled_MissingFamily_IsFalse()
    {
        Assert.False(FontRegistry.IsFamilyInstalled("Darkraise Missing Family 7f3a"));
    }
}

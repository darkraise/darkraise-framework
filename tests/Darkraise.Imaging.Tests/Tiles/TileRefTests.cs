using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Tiles;

public sealed class TileRefTests
{
    [Fact]
    public void Default_IsTransparentInlineUniform()
    {
        TileRef r = default;
        Assert.Equal(TileRefKind.InlineUniform, r.Kind);
        Assert.Equal(0ul, r.Payload);
        Assert.Equal(TileRef.Transparent, r);
    }

    [Fact]
    public void InlineUniform_RoundTripsValuesUpTo62Bits()
    {
        var r = TileRef.InlineUniform(0x3FFF_FFFF_FFFF_FFFFul);
        Assert.Equal(0x3FFF_FFFF_FFFF_FFFFul, r.Payload);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TileRef.InlineUniform(0x4000_0000_0000_0000ul)
        );
    }

    [Fact]
    public void InternedUniform_ResolvesFullWidthBgra16ThroughTable()
    {
        var table = new UniformValueTable();
        ulong opaqueWhite16 = 0xFFFF_FFFF_FFFF_FFFFul; // full-width Bgra16 does not fit inline
        int idx = table.Intern(opaqueWhite16);
        Assert.Equal(idx, table.Intern(opaqueWhite16)); // dedupe
        var r = TileRef.InternedUniform(idx);
        Assert.Equal(TileRefKind.InternedUniform, r.Kind);
        Assert.Equal(opaqueWhite16, r.ResolveUniform(table));
    }

    [Fact]
    public void BufferRef_CarriesHandleAndIsNotUniform()
    {
        var r = TileRef.Buffer(42);
        Assert.Equal(TileRefKind.Buffer, r.Kind);
        Assert.Equal(42, r.BufferHandle);
        Assert.False(r.IsUniform);
    }
}

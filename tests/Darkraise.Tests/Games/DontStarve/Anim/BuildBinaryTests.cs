namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class BuildBinaryTests
{
    internal static BuildFile Sample(bool names = true)
    {
        var b = new BuildFile { Name = "wilson" };
        b.AtlasNames.Add("atlas-0.tex");
        var s = new BuildSymbol { NameHash = b.Names.Add("arm") };
        s.Frames.Add(
            new BuildSymbolFrame
            {
                FrameNumber = 0,
                Duration = 2,
                X = 1,
                Y = 2,
                Width = 32,
                Height = 16,
                VertexStart = 0,
                VertexCount = 6,
            }
        );
        b.Symbols.Add(s);
        for (int i = 0; i < 6; i++)
            b.Vertices.Add(new BuildVertex(i, -i, 0, 0.25f, 0.75f, 0));
        if (!names)
            b.Names.Present = false;
        return b;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WriteThenRead_IsByteIdentical(bool names)
    {
        byte[] bytes = BuildBinary.Write(Sample(names));
        var read = BuildBinary.Read(bytes);
        Assert.Equal(names, read.Names.Present);
        Assert.Equal(bytes, BuildBinary.Write(read));
        Assert.Equal(1u, BitConverter.ToUInt32(bytes, 8));
        Assert.Equal(1u, BitConverter.ToUInt32(bytes, 12));
    }

    [Fact]
    public void Read_TruncatedAtAnyOffset_ThrowsExceptAfterTheVertexTable()
    {
        byte[] full = BuildBinary.Write(Sample());
        int vertexEnd = BuildBinary.Write(Sample(names: false)).Length;
        for (int n = 0; n < full.Length; n++)
        {
            if (n == vertexEnd)
                Assert.False(BuildBinary.Read(full[..n]).Names.Present);
            else
                Assert.Throws<DstFormatException>(() => BuildBinary.Read(full[..n]));
        }
    }

    [Fact]
    public void Read_RejectsOtherVersionsAndBadMagic()
    {
        byte[] bytes = BuildBinary.Write(Sample());
        bytes[4] = 5;
        Assert.Throws<DstFormatException>(() => BuildBinary.Read(bytes));
        bytes[4] = 6;
        bytes[0] = (byte)'X';
        Assert.Throws<DstFormatException>(() => BuildBinary.Read(bytes));
    }
}

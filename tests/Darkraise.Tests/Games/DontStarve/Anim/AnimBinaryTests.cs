namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class AnimBinaryTests
{
    internal static AnimFile Sample()
    {
        var f = new AnimFile();
        var a = new Animation
        {
            Name = "idle",
            Facing = AnimFacing.Right | AnimFacing.Left,
            BankHash = f.Names.Add("wilson"),
            FrameRate = 30,
        };
        var fr = new AnimFrame
        {
            X = -10,
            Y = -20,
            Width = 40,
            Height = 50,
        };
        fr.Events.Add(f.Names.Add("step"));
        fr.Elements.Add(new AnimElement(f.Names.Add("arm"), 2, f.Names.Add("arm_layer"), 1, 0, 0.5f, 1, 3, -4, 0.1f));
        a.Frames.Add(fr);
        a.Frames.Add(new AnimFrame());
        f.Animations.Add(a);
        return f;
    }

    [Fact]
    public void WriteThenRead_IsByteIdenticalAndCountsTotals()
    {
        byte[] bytes = AnimBinary.Write(Sample());
        Assert.Equal(1u, BitConverter.ToUInt32(bytes, 8)); // elements
        Assert.Equal(2u, BitConverter.ToUInt32(bytes, 12)); // frames
        Assert.Equal(1u, BitConverter.ToUInt32(bytes, 16)); // events
        var read = AnimBinary.Read(bytes);
        Assert.Equal(bytes, AnimBinary.Write(read));
        Assert.Empty(read.Diagnostics);
        Assert.Equal(4, read.Names.Entries.Count);
        Assert.Equal(Sample().Animations[0].Frames[0].Elements[0], read.Animations[0].Frames[0].Elements[0]);
    }

    [Fact]
    public void Read_RejectsOtherVersionsAndBadMagic()
    {
        byte[] bytes = AnimBinary.Write(Sample());
        bytes[4] = 5;
        var ex = Assert.Throws<DstFormatException>(() => AnimBinary.Read(bytes));
        Assert.Contains("version 5", ex.Reason, StringComparison.Ordinal);
        bytes[4] = 4;
        bytes[0] = (byte)'X';
        Assert.Throws<DstFormatException>(() => AnimBinary.Read(bytes));
    }

    [Fact]
    public void Read_TruncatedAtAnyOffset_ThrowsOnlyDstFormatException()
    {
        byte[] bytes = AnimBinary.Write(Sample());
        for (int n = 0; n < bytes.Length; n++)
            Assert.Throws<DstFormatException>(() => AnimBinary.Read(bytes[..n]));
        Assert.Throws<DstFormatException>(() => AnimBinary.Read([.. bytes, 0]));
    }

    [Fact]
    public void Read_RecordsMismatchedStoredTotalsAsADiagnostic()
    {
        byte[] bytes = AnimBinary.Write(Sample());
        bytes[8] = 9;
        Assert.Single(AnimBinary.Read(bytes).Diagnostics);
    }
}

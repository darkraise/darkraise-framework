namespace Darkraise.Imaging.Color;

public interface IPixelDepth<TChannel>
    where TChannel : unmanaged
{
    static abstract TChannel MaxValue { get; }
    static abstract float ToUnit(TChannel value);
    static abstract TChannel FromUnit(float unit);
    static abstract TChannel From8(byte value); // 8→16: v*257
    static abstract byte To8(TChannel value); // round-to-nearest
}

public readonly struct Depth8 : IPixelDepth<byte>
{
    public static byte MaxValue => 255;

    public static float ToUnit(byte value) => value * (1f / 255f);

    public static byte FromUnit(float unit) =>
        (byte)System.Math.Clamp((int)(unit * 255f + 0.5f), 0, 255);

    public static byte From8(byte value) => value;

    public static byte To8(byte value) => value;
}

public readonly struct Depth16 : IPixelDepth<ushort>
{
    public static ushort MaxValue => 65535;

    public static float ToUnit(ushort value) => value * (1f / 65535f);

    public static ushort FromUnit(float unit) =>
        (ushort)System.Math.Clamp((int)(unit * 65535f + 0.5f), 0, 65535);

    public static ushort From8(byte value) => (ushort)(value * 257);

    public static byte To8(ushort value) => (byte)((value * 255 + 32767) / 65535);
}

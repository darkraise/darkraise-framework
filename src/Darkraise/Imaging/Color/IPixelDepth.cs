namespace Darkraise.Imaging.Color;

/// <summary>The arithmetic of one sample depth, for code written once over 8-bit and 16-bit channels.</summary>
/// <typeparam name="TChannel">The sample type.</typeparam>
public interface IPixelDepth<TChannel>
    where TChannel : unmanaged
{
    /// <summary>The largest sample value.</summary>
    static abstract TChannel MaxValue { get; }

    /// <summary>The sample as a value in 0..1.</summary>
    /// <param name="value">The sample.</param>
    static abstract float ToUnit(TChannel value);

    /// <summary>The nearest sample to a value in 0..1, clamped to the sample range.</summary>
    /// <param name="unit">The value.</param>
    static abstract TChannel FromUnit(float unit);

    /// <summary>The sample of this depth equal to an 8-bit sample.</summary>
    /// <param name="value">The 8-bit sample.</param>
    static abstract TChannel From8(byte value); // 8→16: v*257

    /// <summary>The nearest 8-bit sample.</summary>
    /// <param name="value">The sample.</param>
    static abstract byte To8(TChannel value); // round-to-nearest
}

/// <summary>The 8-bit depth.</summary>
public readonly struct Depth8 : IPixelDepth<byte>
{
    /// <inheritdoc />
    public static byte MaxValue => 255;

    /// <inheritdoc />
    public static float ToUnit(byte value) => value * (1f / 255f);

    /// <inheritdoc />
    public static byte FromUnit(float unit) => (byte)System.Math.Clamp((int)(unit * 255f + 0.5f), 0, 255);

    /// <inheritdoc />
    public static byte From8(byte value) => value;

    /// <inheritdoc />
    public static byte To8(byte value) => value;
}

/// <summary>The 16-bit depth.</summary>
public readonly struct Depth16 : IPixelDepth<ushort>
{
    /// <inheritdoc />
    public static ushort MaxValue => 65535;

    /// <inheritdoc />
    public static float ToUnit(ushort value) => value * (1f / 65535f);

    /// <inheritdoc />
    public static ushort FromUnit(float unit) => (ushort)System.Math.Clamp((int)(unit * 65535f + 0.5f), 0, 65535);

    /// <inheritdoc />
    public static ushort From8(byte value) => (ushort)(value * 257);

    /// <inheritdoc />
    public static byte To8(ushort value) => (byte)((value * 255 + 32767) / 65535);
}

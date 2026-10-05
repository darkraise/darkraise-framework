namespace Darkraise.Imaging.Testing;

public enum BitDepth
{
    Eight,
    Sixteen,
}

public readonly struct PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public int Channels { get; }
    public BitDepth Depth { get; }
    public byte[] Data { get; }
    public int Stride { get; }
    public int BytesPerSample => Depth == BitDepth.Sixteen ? 2 : 1;

    private PixelBuffer(int w, int h, int channels, BitDepth depth, byte[] data, int stride)
    {
        Width = w;
        Height = h;
        Channels = channels;
        Depth = depth;
        Data = data;
        Stride = stride;
    }

    public static PixelBuffer Allocate(int w, int h, int channels, BitDepth depth)
    {
        int bps = depth == BitDepth.Sixteen ? 2 : 1;
        int stride = w * channels * bps;
        return new PixelBuffer(w, h, channels, depth, new byte[stride * h], stride);
    }

    public static PixelBuffer FromRaw(
        int w,
        int h,
        int channels,
        BitDepth depth,
        byte[] data,
        int stride
    ) => new(w, h, channels, depth, data, stride);

    private int Offset(int x, int y, int c) => y * Stride + (x * Channels + c) * BytesPerSample;

    public int SampleAt(int x, int y, int c)
    {
        int o = Offset(x, y, c);
        return Depth == BitDepth.Sixteen ? Data[o] | (Data[o + 1] << 8) : Data[o];
    }

    public void SetSample(int x, int y, int c, int value)
    {
        int o = Offset(x, y, c);
        if (Depth == BitDepth.Sixteen)
        {
            Data[o] = (byte)(value & 0xFF);
            Data[o + 1] = (byte)((value >> 8) & 0xFF);
        }
        else
        {
            Data[o] = (byte)value;
        }
    }
}

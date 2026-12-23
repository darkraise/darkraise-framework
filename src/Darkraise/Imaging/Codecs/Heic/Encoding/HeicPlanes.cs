namespace Darkraise.Imaging.Codecs.Heic.Encoding;

// The samples a frame is coded from, row by row without padding, each below 1 << bitDepth. Width and Height are the
// frame's rounded up to even; no level limits them, because a picture above the largest level is coded as a grid of views
// of these planes. Cb and Cr are both null for 4:0:0 and otherwise hold (Width / 2) * (Height / 2) samples; Alpha holds
// Width * Height, or is null when the format has none or every sample is opaque.
internal sealed record HeicPlanes(int Width, int Height, ushort[] Y, ushort[]? Cb, ushort[]? Cr, ushort[]? Alpha);

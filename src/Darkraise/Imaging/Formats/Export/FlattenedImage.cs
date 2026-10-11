using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Export;

/// <summary>
/// A document's flattened picture as 8-bit straight-alpha RGBA rows, top to bottom, with no padding, in
/// sRGB (modder-adoption spec §3.2). <see cref="Rgba"/> holds <c>Size.Width * Size.Height * 4</c> bytes.
/// </summary>
public sealed record FlattenedImage(SizeI Size, byte[] Rgba);

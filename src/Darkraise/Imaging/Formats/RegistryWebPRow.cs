using System.Collections.Immutable;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats;

// The old registry lists WebP only as a plug-in row; this supplies that row from the engine's codec registry. Open and
// place no longer reach a plug-in, so its Decode is never called.
internal sealed class RegistryWebPRow(IImageCodec codec) : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.WebP;

    public ImmutableArray<string> Extensions { get; } = [.. codec.Format.Extensions];

    public bool AdvertisesEncode => false;

    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) =>
        throw new InvalidOperationException("Open and place decode WebP through EngineOptions.Codecs.");
}

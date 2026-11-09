using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats.Clipboard;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>D136's clipboard text: the transport reads and writes CF_UNICODETEXT, and one without text says so.</summary>
public sealed class ClipboardTransportTextTests
{
    private sealed class ImageOnlyTransport : IClipboardTransport
    {
        public IReadOnlyList<ClipboardSourceFormat> AvailableFormats() => [];

        public ReadOnlyMemory<byte> ReadBytes(ClipboardSourceFormat format) => ReadOnlyMemory<byte>.Empty;

        public ImmutableArray<string> ReadPaths() => [];

        public void WriteTransaction(ClipboardPayload payload) { }
    }

    [Fact]
    public void ATransportWithoutText_ReadsNone_AndRefusesAWrite()
    {
        IClipboardTransport transport = new ImageOnlyTransport();

        Assert.Null(transport.ReadText());
        Assert.Throws<NotSupportedException>(() => transport.WriteText("caption"));
    }

    [Fact]
    public void TheFakeTransport_HoldsTheTextWritten()
    {
        var transport = new FakeClipboardTransport();

        transport.WriteText("caption");

        Assert.Equal("caption", transport.ReadText());
        Assert.Equal(1, transport.WriteCalls);
    }
}

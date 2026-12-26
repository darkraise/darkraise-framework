using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;
using Darkraise.Tests.Imaging.Formats.Raw.Canon;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// What hostile and unwelcome files do to the public decoder, for every cut of every maker.
public class VendorLimitsTests
{
    private static readonly RawDecoder s_decoder = new();

    public static TheoryData<string, string> Cases => VendorRawCorpusTests.Cases;

    // A decoder of the build without Formats/Raw/LibRaw refuses its form by name before it looks at the size.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_picture_over_the_limits_is_refused_before_it_is_rented(string part, string id)
    {
        using IByteSource source = Open(part, id);
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1000 };

        long requested = CompactMakers.Requested(() =>
            Assert.Throws<ImageLimitExceededException>(() =>
                s_decoder.DecodeCameraSpace(source, limits, new CountingSink(), TestContext.Current.CancellationToken)
            )
        );

        Assert.InRange(requested, 0, 1 << 20);
    }

    // The token is asked at every row, block or tile, so a read is the most that follows for each of the eight threads. A line
    // of a wavelet picture is made from ten bands, each with a window of its own, and four threads take its four planes.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_cancelled_decode_stops_reading(string part, string id)
    {
        LaterFolder.SkipWithout(id);
        using IByteSource inner = Open(part, id);
        long samples = Assert.Single(VendorCase.Load(part), item => item.Id == id).Ranges.Max(range => (long)range.Length);
        using var cancellation = new CancellationTokenSource();
        var source = new CancellingSource(inner, samples / 4, cancellation);

        try
        {
            s_decoder.DecodeCameraSpace(source, DecodeLimits.Default, new CountingSink(), cancellation.Token);
            Assert.False(cancellation.IsCancellationRequested, "The decode went on to its end.");
        }
        catch (OperationCanceledException)
        {
            Assert.True(
                source.ReadsAfter <= (part is "crx" or "gopro" || id.StartsWith("canon-", StringComparison.Ordinal) ? 40 : 8),
                $"{source.ReadsAfter} reads after"
            );
        }
        catch (RawDecodeException) when (!LaterFolder.IsPresent) { }
    }

    // Damaged bytes, most of them in the headers, through all three members of the decoder.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_damaged_file_fails_only_as_the_decoder_documents(string part, string id)
    {
        const int Mutations = 12;
        const int HeaderBytes = 4096;
        VendorCase item = Assert.Single(VendorCase.Load(part), item => item.Id == id);
        using IByteSource inner = item.Open();
        int kept = item.Ranges.Sum(range => range.Length);
        var random = new Random(20261226);
        for (int i = 0; i < Mutations; i++)
        {
            (long, byte)[] changes = new (long, byte)[1 + i % 3];
            for (int k = 0; k < changes.Length; k++)
                changes[k] = (PlaceOf(item, random.Next(i % 4 == 3 ? kept : HeaderBytes)), (byte)random.Next(256));
            AssertFailsAsDocumented(new CanonFiles.Damaged(inner, inner.Length, changes), string.Join(", ", changes));
        }

        for (int eighth = 0; eighth < 8; eighth += 3)
            AssertFailsAsDocumented(
                new CanonFiles.Damaged(inner, PlaceOf(item, (int)((long)kept * eighth / 8))),
                $"{eighth} eighths"
            );
    }

    // No number of a compression, a sample depth or a photometric form leads to a decoder that is not there.
    [Theory]
    [InlineData(259)]
    [InlineData(258)]
    [InlineData(262)]
    public void Every_number_of_a_form_in_a_DNG_is_decoded_or_refused(ushort tag)
    {
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1 << 16 };
        TiffTestDirectory? changed = null;
        byte[] file = DngTestFile.Build(raw => changed = raw.Set(tag, 3, 0x5A5A));
        int place = file.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x5A, 0x5A]);
        Assert.True(place > 0);

        for (int number = 0; number <= ushort.MaxValue; number++)
        {
            BitConverter.TryWriteBytes(file.AsSpan(place), (ushort)number);
            Exception? failure = Record.Exception(() =>
                s_decoder.DecodeCameraSpace(ByteSource.FromMemory(file), limits, new CountingSink(), CancellationToken.None)
            );
            if (failure is not (null or RawDecodeException or ImageLimitExceededException))
                Assert.Fail($"{tag} = {number}: {failure}");
        }

        Assert.NotNull(changed);
    }

    private static void AssertFailsAsDocumented(IByteSource source, string what)
    {
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1 << 23, MaxDecompressedBytes = 256 << 20 };
        CancellationToken token = TestContext.Current.CancellationToken;
        Check(() => s_decoder.ReadCameraColor(source, limits, token));
        Check(() => s_decoder.DecodePreview(source, limits, new SizeI(256, 256), new CountingSink(), token));
        Check(() => s_decoder.DecodeCameraSpace(source, limits, new CountingSink(), token));

        void Check(Action read)
        {
            Exception? failure = Record.Exception(read);
            Assert.True(failure is null or RawDecodeException or ImageLimitExceededException, $"{what}: {failure}");
        }
    }

    private static IByteSource Open(string part, string id) => Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();

    // The place in the file of a byte of the kept ranges.
    private static long PlaceOf(VendorCase item, int place)
    {
        foreach ((int offset, int length) in item.Ranges)
        {
            if (place < length)
                return offset + place;
            place -= length;
        }

        return item.Ranges[^1].Offset + item.Ranges[^1].Length;
    }

    // Cancels when it has given that many bytes.
    private sealed class CancellingSource(IByteSource inner, long bytes, CancellationTokenSource cancellation) : IByteSource
    {
        private long _left = bytes;
        private int _readsAfter;

        public int ReadsAfter => _readsAfter;

        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (cancellation.IsCancellationRequested)
                Interlocked.Increment(ref _readsAfter);
            else if (Interlocked.Add(ref _left, -destination.Length) < 0)
                cancellation.Cancel();
            return inner.ReadAt(offset, destination);
        }

        public void Dispose() { }
    }
}

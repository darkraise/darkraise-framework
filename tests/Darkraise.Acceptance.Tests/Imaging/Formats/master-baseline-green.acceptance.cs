using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Acceptance tests for the master-baseline-green spec's C# statements (A4, A5), written from its text. The other
// statements are in tools/tests/test_master_baseline_green_acceptance.py.
public sealed class MasterBaselineGreenAcceptance
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task a4_a_mimetype_entry_declaring_fewer_bytes_than_it_holds_is_refused_with_nothing_resident()
    {
        string path = VerificationAssets.Locate().Resolve("corpus.malformed", "mimetype-declares-undersized.dfp");
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

        var ex = await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );

        Assert.Contains("mimetype", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    [Theory]
    [InlineData(256, 1_000_000)]
    [InlineData(256, 100)]
    [InlineData(4096, 4096)]
    public void a5_a_stream_producing_more_than_the_cap_is_refused_naming_the_cap_after_at_most_one_buffer_past_it(
        int cap,
        int chunk
    )
    {
        using var source = new EndlessStream(chunk);

        var ex = Assert.Throws<MalformedFileException>(() => DfpReader.ReadCapped(source, cap, "mimetype"));

        Assert.Contains(cap.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
        Assert.Contains("mimetype", ex.Message, StringComparison.Ordinal);
        Assert.True(source.Produced > cap, $"produced {source.Produced}: the cap was never crossed");
        Assert.True(
            source.Produced <= cap + source.LargestRequest,
            $"produced {source.Produced} bytes for a cap of {cap} and a buffer of {source.LargestRequest}"
        );
    }

    [Fact]
    public void a5_a_stream_producing_exactly_the_cap_is_returned_whole()
    {
        byte[] exact = new byte[256];
        Array.Fill(exact, (byte)7);
        using var source = new MemoryStream(exact);

        Assert.Equal(exact, DfpReader.ReadCapped(source, 256, "mimetype"));
    }

    private sealed class EndlessStream(int chunk) : Stream
    {
        public long Produced { get; private set; }

        public int LargestRequest { get; private set; }

        // A reader that ignores its cap would otherwise read until memory runs out: past 16 MiB the test fails instead.
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Produced > 16 * 1024 * 1024)
                throw new InvalidOperationException("read past the cap");
            LargestRequest = Math.Max(LargestRequest, count);
            int n = Math.Min(count, chunk);
            Array.Fill(buffer, (byte)1, offset, n);
            Produced += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

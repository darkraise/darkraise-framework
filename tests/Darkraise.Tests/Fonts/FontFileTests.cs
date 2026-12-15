using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

public sealed class FontFileTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_font_keeps_its_own_copy()
    {
        byte[] data = new SfntBuilder().Set("GSUB", [1, 2, 3]).Build();
        FontFile font = FontFile.Load(data, cancellationToken: Token);

        Array.Clear(data);

        Assert.Equal(500, font.Faces[0].DefaultInstance.GetAdvanceWidth(0));
        Assert.True(font.Faces[0].TryGetTable("GSUB", out ReadOnlyMemory<byte> table));
        Assert.Equal([1, 2, 3], table.ToArray());
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 400_000)]
    [InlineData(false, 400_000)]
    public async Task A_stream_loads_from_its_position(bool seekable, int padding)
    {
        byte[] font = new SfntBuilder().Set("GSUB", new byte[padding]).Build();
        using var memory = new MemoryStream([9, 9, .. font]);
        memory.Position = 2;
        using Stream stream = seekable ? memory : new ForwardStream(memory);

        FontFile loaded = await FontFile.ReadAsync(stream, cancellationToken: Token);

        Assert.True(loaded.Faces[0].TryGetTable("GSUB", out ReadOnlyMemory<byte> table));
        Assert.Equal(padding, table.Length);
        Assert.True(memory.CanRead);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_file_cap_holds_before_the_buffer_is_requested(bool seekable)
    {
        byte[] font = new SfntBuilder().Build();
        var exact = new FontLoadOptions { Limits = new FontLimits { MaxFileBytes = font.Length } };
        var tight = new FontLoadOptions { Limits = new FontLimits { MaxFileBytes = font.Length - 1 } };
        Assert.Single((await FontFile.ReadAsync(Open(), exact, Token)).Faces);
        Assert.Single(FontFile.Load(font, exact, Token).Faces);

        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            await Assert.ThrowsAsync<ImageLimitExceededException>(() => FontFile.ReadAsync(Open(), tight, Token));
            Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(font, tight, Token));
            using IByteSource source = ByteSource.FromMemory(font);
            Assert.Throws<ImageLimitExceededException>(() => FontFile.ReadInfo(source, tight, Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.All(requested, bytes => Assert.True(bytes < font.Length, $"{bytes} bytes were requested"));

        Stream Open() => seekable ? new MemoryStream(font) : new ForwardStream(new MemoryStream(font));
    }

    // Each byte of a name is charged as the two bytes of the character it may become.
    [Fact]
    public void The_unpacked_names_are_capped()
    {
        byte[] font = new SfntBuilder().Set("name", Names((3, 1, 0x0409, 1, Utf16("Family")))).Build();

        Assert.Single(FontFile.Load(font, Limits(24), Token).Faces);
        Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(font, Limits(23), Token));

        static FontLoadOptions Limits(int bytes) => new() { Limits = new FontLimits { MaxDecompressedBytes = bytes } };
    }

    [Fact]
    public void Limits_refuse_values_out_of_range()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FontLimits { MaxFileBytes = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FontLimits { MaxDecompressedBytes = int.MaxValue });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FontLimits { MaxTables = -1 });
        Assert.Equal(Array.MaxLength, new FontLimits { MaxFaces = Array.MaxLength }.MaxFaces);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("GIF89a and more bytes")]
    public void Data_that_is_no_font_is_unsupported(string text)
    {
        Assert.Throws<UnsupportedFormatException>(() => FontFile.Load(Encoding.ASCII.GetBytes(text)));
    }

    [Fact]
    public async Task A_cancelled_token_stops_every_entry_point()
    {
        byte[] font = new SfntBuilder().Build();
        var cancelled = new CancellationToken(canceled: true);
        using IByteSource source = ByteSource.FromMemory(font);

        Assert.Throws<OperationCanceledException>(() => FontFile.Load(font, cancellationToken: cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FontFile.ReadAsync(new MemoryStream(font), cancellationToken: cancelled)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FontFile.ReadInfoAsync(source, cancellationToken: cancelled)
        );
    }

    [Fact]
    public async Task The_description_reads_only_the_tables_it_needs()
    {
        byte[] font = new SfntBuilder()
            .Set("name", Names((3, 1, 0x0409, 1, Utf16("Family"))))
            .Set("post", Words([2, 0, .. new int[14], .. new int[5000]]))
            .Set("GSUB", new byte[50_000])
            .Build();
        using var source = new CountingSource(font);

        FontInfo info = Assert.Single(await FontFile.ReadInfoAsync(source, cancellationToken: Token));

        Assert.Equal("Family", info.Names.Family);
        Assert.Equal(FontFormat.TrueType, info.Format);
        Assert.InRange(source.BytesRead, 1, 400);
    }

    [Fact]
    public void Collection_members_that_share_tables_are_read_once()
    {
        byte[] names = Names((3, 1, 0x0409, 1, Utf16(new string('n', 4000))));
        byte[] font = new SfntBuilder().Set("name", names).BuildCollection(50);
        using var source = new CountingSource(font);

        IReadOnlyList<FontInfo> infos = FontFile.ReadInfo(source, new FontLoadOptions(), Token);

        Assert.Equal(50, infos.Count);
        Assert.InRange(source.BytesRead, names.Length, font.Length);
    }

    [Fact]
    public void A_source_that_ends_early_is_malformed()
    {
        using var source = new CountingSource(new SfntBuilder().Build(), missing: 60);

        Assert.Throws<MalformedFileException>(() => FontFile.ReadInfo(source, new FontLoadOptions(), Token));
    }

    private sealed class ForwardStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 1000));

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // Counts what is read; `missing` bytes at the end are announced and never delivered.
    private sealed class CountingSource(byte[] data, int missing = 0) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(data.AsMemory(0, data.Length - missing));

        public long BytesRead { get; private set; }

        public long Length => data.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int read = _inner.ReadAt(offset, destination);
            BytesRead += read;
            return read;
        }

        public void Dispose() => _inner.Dispose();
    }
}

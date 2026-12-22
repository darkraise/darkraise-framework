using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

public sealed class FloatRowsFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"float_rows_{Guid.NewGuid():N}.f32");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Reads_little_endian_rows()
    {
        File.WriteAllBytes(_path, [0x00, 0x00, 0x80, 0x3F, 0x00, 0x00, 0x00, 0xC0]);

        Assert.Equal([1.0f, -2.0f], FloatRowsFile.Read(_path, 2, 1, 1));

        File.WriteAllBytes(_path, [0x00, 0x00, 0x80, 0x3F, 0x00, 0x00, 0x00]);
        var ex = Assert.Throws<InvalidDataException>(() => FloatRowsFile.Read(_path, 2, 1, 1));
        Assert.Contains("7", ex.Message, StringComparison.Ordinal);
        Assert.Contains("8", ex.Message, StringComparison.Ordinal);
    }
}

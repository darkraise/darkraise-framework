using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.IO;

public sealed class AllocationHookTests
{
    [Fact]
    public void Allocate_reports_bytes_before_allocating()
    {
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            var array = AllocationHook.Allocate<long>(1000);

            Assert.Equal(1000, array.Length);
            Assert.Equal([8000L], requested);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void Allocate_refuses_counts_past_array_max_length()
    {
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => AllocationHook.Allocate<byte>(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => AllocationHook.Allocate<byte>((long)Array.MaxLength + 1));
            Assert.Empty(requested);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void Codec_buffers_and_the_legacy_hook_see_every_request()
    {
        var acquired = new List<int>();
        CodecBuffers.AcquiredForTests = acquired.Add;
        try
        {
            var rented = CodecBuffers.Rent(100);
            CodecBuffers.Return(rented);
            CodecBuffers.Allocate(7);
            AllocationHook.Allocate<int>(5);

            Assert.Equal([100, 7, 20], acquired);

            AllocationHook.Report(5_000_000_000);

            Assert.Equal(int.MaxValue, acquired[^1]);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Null(AllocationHook.Requested);
        Assert.Null(CodecBuffers.AcquiredForTests);

        Action<long> direct = _ => { };
        AllocationHook.Requested = direct;
        try
        {
            Assert.Null(CodecBuffers.AcquiredForTests);
            CodecBuffers.AcquiredForTests = null;
            Assert.Same(direct, AllocationHook.Requested);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void The_hook_is_per_thread()
    {
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            var other = new Thread(() => AllocationHook.Allocate<byte>(64));
            other.Start();
            other.Join();

            Assert.Empty(requested);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }
}

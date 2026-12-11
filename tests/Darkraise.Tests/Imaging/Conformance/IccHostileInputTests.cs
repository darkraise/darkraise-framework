using System.Diagnostics;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

// ColorProfile.Parse and ColorTransform.Create on damaged profiles, called directly: a result or a FileFormatException
// subclass, inside the time and allocation bounds of the design's untrusted-input rules.
[Trait("Category", "Conformance")]
public sealed class IccHostileInputTests
{
    private const int LargestTruncatedProfile = 64 * 1024;
    private const int CorruptedBytes = 512;
    private const long FixedAllocation = 4L * 1024 * 1024;
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10);

    private static readonly Lazy<IccCorpus> Corpus = new(IccCorpus.Load);

    [Fact]
    public void Truncations_and_corruptions_fail_cleanly()
    {
        string[] corrupted = ["cases/profiles/srgb-lcms.icc", "cases/profiles/cmyk-lut16.icc"];
        IReadOnlyList<string> profiles = IccCorpus.ProfileFiles();
        Apply(Corpus.Value.Availability([.. profiles]));
        Assert.All(corrupted, file => Assert.Contains(file, profiles));

        int calls = 0;
        foreach (string file in profiles)
        {
            byte[] whole = IccCorpus.ReadFile(file);
            if (whole.Length > LargestTruncatedProfile)
                continue;
            for (int length = 0; length < whole.Length; length++)
            {
                Check(whole.AsMemory(0, length), $"{file} truncated to {length} bytes");
                calls++;
            }
        }

        foreach (string file in corrupted)
        {
            byte[] bytes = IccCorpus.ReadFile(file);
            for (int offset = 0; offset < CorruptedBytes; offset++)
            {
                byte original = bytes[offset];
                foreach (byte value in new[] { (byte)0x00, (byte)0xFF, (byte)(original + 1) })
                {
                    if (value == original)
                        continue;
                    bytes[offset] = value;
                    Check(bytes, $"{file} with byte {offset} set to 0x{value:X2}");
                    calls++;
                }
                bytes[offset] = original;
            }
        }

        // The profiles of at most 64 KiB hold more bytes than this together; the sweep must not pass by doing nothing.
        Assert.True(calls > 50_000, $"only {calls} calls ran");
    }

    private static void Check(ReadOnlyMemory<byte> profile, string what)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        try
        {
            ColorProfile parsed = ColorProfile.Parse(profile);
            ColorTransform.Create(parsed, DeviceFormat(parsed), ColorProfile.SRgb, PixelFormat.Rgb16);
        }
        catch (FileFormatException) { }
        catch (Exception other)
        {
            Assert.Fail($"{what}: {other.GetType().Name}: {other.Message}");
        }
        clock.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(clock.Elapsed < CallLimit, $"{what}: the call took {clock.Elapsed.TotalSeconds:F1} s");
        long allowed = (4L * profile.Length) + FixedAllocation;
        Assert.True(allocated <= allowed, $"{what}: {allocated} bytes allocated, {allowed} allowed");
    }

    private static PixelFormat DeviceFormat(ColorProfile profile) =>
        profile.ColorSpace switch
        {
            ColorSpaceClass.Gray => PixelFormat.Gray16,
            ColorSpaceClass.Cmyk => PixelFormat.Cmyk16,
            ColorSpaceClass.Lab => new PixelFormat(ColorModel.Lab, SampleType.UInt16),
            _ => PixelFormat.Rgb16,
        };

    private static void Apply(ConformanceVerdict? verdict)
    {
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }
}

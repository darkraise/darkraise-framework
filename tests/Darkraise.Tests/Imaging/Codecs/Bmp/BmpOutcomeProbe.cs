using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

// Records what today's BmpCodec does with every file tools/conformance/bmp_outcome_probe.py writes, for the list of
// outcomes the simple-formats epic changes (tools/conformance/bmp_outcome_changes.json). It runs only when
// DARKRAISE_BMP_PROBE_DIR names the probe's directory.
public sealed class BmpOutcomeProbe
{
    [Fact]
    public void WritesTodaysOutcomeBesideEveryProbeFile()
    {
        string? directory = Environment.GetEnvironmentVariable("DARKRAISE_BMP_PROBE_DIR");
        if (string.IsNullOrEmpty(directory))
            return;

        var codec = new BmpCodec();
        foreach (string path in Directory.GetFiles(directory, "*.bmp"))
        {
            string stem = Path.Combine(directory, Path.GetFileNameWithoutExtension(path));
            File.Delete(stem + ".today.pam");
            File.Delete(stem + ".today.txt");
            try
            {
                var sink = new MemoryPixelSink();
                codec.Decode(ByteSource.FromMemory(File.ReadAllBytes(path)), new DecodeRequest(), sink, CancellationToken.None);
                byte[] header = Encoding.ASCII.GetBytes(
                    $"P7\nWIDTH {sink.Size.Width}\nHEIGHT {sink.Size.Height}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n"
                );
                byte[] rgba = [.. sink.Pixels];
                for (int i = 0; i < rgba.Length; i += 4)
                    (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
                File.WriteAllBytes(stem + ".today.pam", [.. header, .. rgba]);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                File.WriteAllText(stem + ".today.txt", $"{ex.GetType().Name}\n{ex.Message.ReplaceLineEndings(" ")}\n");
            }
        }
    }
}

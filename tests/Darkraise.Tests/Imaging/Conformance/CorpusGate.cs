using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

internal static class CorpusGate
{
    // Skips a row whose gate is not selected or whose files are not fetched, and fails it when its gate was asked for.
    public static void SkipOrFail(string assetId, Func<string, string> pathOf, params string[] files)
    {
        AssetGate gate = VerificationAssets.Locate().Register.ById(assetId).Gate;
        ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        if (gates is ConformanceGates.Unknown unknown)
            Assert.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(gate))
            Assert.Skip($"gate {ConformanceGates.GateName(gate)} not selected");
        foreach (string file in files)
        {
            string path = pathOf(file);
            string? missing =
                !File.Exists(path) ? $"corpus not generated: {file}"
                : IsPointer(path) ? $"LFS object not fetched: {file}"
                : null;
            if (missing is null)
                continue;
            if (gates is ConformanceGates.Only)
                Assert.Fail(missing);
            Assert.Skip(missing);
        }
    }

    private static bool IsPointer(string path)
    {
        Span<byte> head = stackalloc byte[24];
        using FileStream stream = File.OpenRead(path);
        int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return head[..read].StartsWith("version https://git-lfs"u8);
    }
}

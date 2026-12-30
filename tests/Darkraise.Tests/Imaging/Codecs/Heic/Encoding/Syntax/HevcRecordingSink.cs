using System.Globalization;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Syntax;

// Keeps the bins as text: "context:value" for a context coded one, "value/count" for bypass bins, "end:value" for a
// terminating one.
internal struct HevcRecordingSink : IHevcBinSink
{
    public HevcRecordingSink() { }

    internal List<string> Bins { get; } = [];

    public readonly void Bin(int context, int value) => Add($"{context}:{value}");

    public readonly void Bypass(uint value, int count)
    {
        if (count > 0)
            Add($"{value & (uint)((1UL << count) - 1)}/{count}");
    }

    public readonly void Terminate(int value) => Add($"end:{value}");

    private readonly void Add(FormattableString bin) => Bins.Add(bin.ToString(CultureInfo.InvariantCulture));
}

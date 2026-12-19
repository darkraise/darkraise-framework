namespace Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

// The CTU-layer syntax elements a decode read, one line each in the form of the patched reference decoder's trace
// (tools/conformance/hevc_hm_patches/1-trace.patch): "<name> <x> <y><values>", x and y the luma position of the CTB,
// CU or TU the element belongs to and values each led by a space; tests compare the lines with syntax-trace.json.
internal sealed class HevcCtuTrace
{
    internal List<string> Lines { get; } = [];

    internal void Add(string name, int x, int y, FormattableString values) =>
        Lines.Add(FormattableString.Invariant($"{name} {x} {y}{FormattableString.Invariant(values)}"));
}

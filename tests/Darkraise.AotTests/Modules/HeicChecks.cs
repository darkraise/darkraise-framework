using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// Three embedded heic corpus files (the aot job checks out without LFS): a 2x2 grid with an alpha grid, an image with
// alpha and depth items, and a 10-bit image. Every coded item is decoded with the HEVC kernels forced to each width and
// its planes compared with the MD5s cases.json records, which are dec265's planes (HeicPlaneTests holds the JIT run to
// them).
internal static class HeicChecks
{
    private const string Module = "Imaging/Codecs/Heic";
    private static readonly SimdWidth[] Widths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];

    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new(
                Module,
                "a 2x2 grid with an alpha grid decodes to its reference planes",
                c =>
                    Planes(
                        c,
                        HeicSamples.AlphaGrid,
                        [
                            (
                                1,
                                "6a23bf7c33700fa12e119fb872002ee7",
                                "651b50b13c239efce327c7612e2f2078",
                                "d6e36ff2e4dc1247731f02ceb2cde0c2"
                            ),
                            (
                                2,
                                "a09a2c805e853bc277cce434cbb33794",
                                "374a244b66afa894de27dfe304826620",
                                "d50824d03d8c559317928ccd08113226"
                            ),
                            (
                                3,
                                "1873adb8d67cb18f37b03dce8b9ea975",
                                "645cae4fcf7daab69052abbed93e4221",
                                "abd4a1662d5c4e021df115f28eefbe05"
                            ),
                            (
                                4,
                                "6eb5c7ca12712fb12a2dfe607e9047b8",
                                "8aed4aabc50e6906b51d74f18ad98041",
                                "6b9d55f4df6003b467d45bbfc3610e21"
                            ),
                            (6, "be56824ecfd3ee899c375239ec129268", null, null),
                            (7, "9477521ef258da5edcc9513ace7cc392", null, null),
                            (8, "2a4f7d2726414ff2837de4ef4b6f705a", null, null),
                            (9, "409ec60300d95b5eb440ff80c36e1e62", null, null),
                        ]
                    )
            )
        );
        checks.Add(
            new(
                Module,
                "an image with alpha and depth decodes to its reference planes",
                c =>
                    Planes(
                        c,
                        HeicSamples.AlphaDepth,
                        [
                            (
                                1,
                                "2397fe12f39a9a2b2bf1182d68a8ae6a",
                                "d0f998174db7cc2b5eafffad6adf3a87",
                                "174441e222636a15d6123fe3b485f30c"
                            ),
                            (2, "9768805c457599ec47152cc53bc9c6be", null, null),
                            (3, "d56d37c286d85ba0c8aa9b3e43a7e101", null, null),
                        ]
                    )
            )
        );
        checks.Add(
            new(
                Module,
                "a 10-bit image decodes to its reference planes",
                c =>
                    Planes(
                        c,
                        HeicSamples.Single10,
                        [
                            (
                                1,
                                "6e1ad55f4f60077cd9a3b012040709cb",
                                "9a0be9e981e25b23d867a659ad68bc2d",
                                "7857da948e7e5e4e39fb110e7a6a85a6"
                            ),
                        ]
                    )
            )
        );
    }

    private static void Planes(CheckContext context, byte[] file, (uint Item, string Y, string? U, string? V)[] expected)
    {
        foreach (SimdWidth width in Widths)
        {
            using (HevcSimd.Force(width))
            {
                var budget = new HeifDecodeBudget(new DecodeLimits());
                HeifImageDescription description = HeifImageReader.Read(
                    ByteSource.FromMemory(file),
                    budget,
                    HeicCodec.UnderstoodProperties,
                    CancellationToken.None
                );
                var composer = new HeifImageComposer(HeicCodec.FormatId, description, new HevcCodedImageDecoder(), budget);
                Dictionary<uint, HeifImageNode> nodes = Nodes(description);
                foreach ((uint item, string y, string? u, string? v) in expected)
                {
                    if (!nodes.TryGetValue(item, out HeifImageNode? node))
                    {
                        context.Require(false, $"item {item} is not in the image's tree");
                        continue;
                    }

                    YuvPlanes planes = composer.ComposePlanes(node, null, CancellationToken.None).Planes;
                    string got =
                        $"{Md5(planes.Y)} {(planes.U is null ? "-" : Md5(planes.U))} {(planes.V is null ? "-" : Md5(planes.V))}";
                    string want = $"{y} {u ?? "-"} {v ?? "-"}";
                    context.Require(got == want, $"the {width} decode of item {item} gives planes {got}, not {want}");
                }
            }
        }
    }

    // Every node of the primary's tree and of its auxiliaries' trees, by item id.
    private static Dictionary<uint, HeifImageNode> Nodes(HeifImageDescription description)
    {
        var nodes = new Dictionary<uint, HeifImageNode>();
        Walk(description.Primary, nodes);
        foreach (HeifAuxiliaryItem auxiliary in description.Auxiliaries)
            Walk(auxiliary.Image, nodes);
        return nodes;
    }

    private static void Walk(HeifImageNode node, Dictionary<uint, HeifImageNode> nodes)
    {
        nodes[node.ItemId] = node;
        switch (node)
        {
            case HeifGridNode grid:
                foreach (HeifImageNode tile in grid.Tiles)
                    Walk(tile, nodes);
                break;
            case HeifIdentityNode identity:
                Walk(identity.Source, nodes);
                break;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The corpus's plane references are MD5s."
    )]
    private static string Md5(ReadOnlySpan<ushort> samples) =>
        Convert.ToHexStringLower(MD5.HashData(MemoryMarshal.AsBytes(samples)));
}

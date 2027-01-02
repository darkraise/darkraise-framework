using Darkraise.Imaging;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Net;

namespace Darkraise.Tests.Inference;

/// <summary>
/// Which part of the engine may name which: a backend never names the other one, and nothing names <c>Darkraise.Net</c> or a
/// provider of <c>Darkraise.Llm</c>, so the engine is there in a build without <c>Net</c>.
/// </summary>
public sealed class InferenceLayeringTests
{
    private const string Root = "Darkraise.Inference";

    private static readonly string[] Everything =
    [
        "Compute",
        "Cpu",
        "Vulkan",
        "Files",
        "Quantization",
        "Tokenization",
        "Templates",
        "Architectures",
        "Running",
        "Constraints",
        "NGrams",
        "Evaluation",
        "Translation",
    ];

    private static readonly Dictionary<string, string[]> PartsBelow = new()
    {
        [""] = Everything,
        ["Translation"] = Everything,
        // The host chooses tokens with the kernels of the processor, whatever the model runs on.
        ["Running"] = ["Compute", "Architectures", "Tokenization", "Constraints", "Cpu"],
        ["Architectures"] = ["Compute", "Files", "Quantization"],
        ["Constraints"] = ["Tokenization"],
        ["Tokenization"] = ["Files"],
        ["Cpu"] = ["Compute", "Quantization"],
        ["Vulkan"] = ["Compute", "Quantization"],
        ["Quantization"] = ["Compute"],
        ["Compute"] = [],
        ["Files"] = [],
        ["Templates"] = [],
        ["NGrams"] = [],
        ["Evaluation"] = [],
    };

    // Of the rest of the library, by their exact namespace. Every part may name the first two.
    private static readonly string[] SharedOutside = ["Darkraise", "Darkraise.IO"];

    private static readonly Dictionary<string, string[]> Outside = new()
    {
        [""] = ["Darkraise.DependencyInjection", "Darkraise.Llm", "Darkraise.Text", "Darkraise.Translation"],
        ["Translation"] = ["Darkraise.Translation"],
        ["Tokenization"] = ["Darkraise.Text.Unicode"],
        ["Templates"] = ["Darkraise.Text.Unicode"],
    };

    private static readonly Type[] Failures =
    [
        typeof(FileFormatException),
        typeof(MalformedFileException),
        typeof(UnsupportedFormatException),
    ];

    [Fact]
    public void Every_part_names_only_the_parts_below_it()
    {
        Type[] types = [.. typeof(ModelLoadOptions).Assembly.GetTypes().Where(type => PartOf(type) is not null)];
        Assert.Contains(typeof(ModelLoadOptions), types);
        Assert.Contains(typeof(ComputeGraph), types);

        string[] convictions = [.. types.SelectMany(Convictions).Distinct().Order(StringComparer.Ordinal)];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void What_a_part_may_not_name_is_convicted()
    {
        Assert.False(MayName("Cpu", typeof(ProtobufReader)));
        Assert.False(MayName("Evaluation", typeof(ComputeGraph)));
        Assert.True(MayName("Quantization", typeof(ComputeGraph)));
        Assert.False(MayName("Files", typeof(ComputeGraph)));
        Assert.True(MayName("Files", typeof(TensorType)));

        Assert.True(MayName("", typeof(IChatClient)));
        Assert.False(MayName("Compute", typeof(IChatClient)));
        Assert.False(MayName("", typeof(AnthropicClient)));
        Assert.False(MayName("", typeof(DnsHelper)));
        Assert.True(MayName("Files", typeof(MalformedFileException)));
        Assert.False(MayName("Files", typeof(ImagingException)));
    }

    private static IEnumerable<string> Convictions(Type type)
    {
        string part = PartOf(type)!;
        Assert.True(PartsBelow.ContainsKey(part), $"{type.FullName}: the part '{part}' has no line here");
        // The one type that chooses between the backends names both.
        bool chooses = type == typeof(BackendSelector) || type.DeclaringType == typeof(BackendSelector);
        return IlTypeReferences
            .WithSignatures(type)
            .Where(referenced => !MayName(part, referenced) && !(chooses && PartOf(referenced) is "Cpu" or "Vulkan"))
            .Select(referenced => $"{type.FullName} -> {referenced.FullName}");
    }

    private static bool MayName(string part, Type referenced)
    {
        // The number format of a tensor is a word of every part that reads or stores one.
        if (PartOf(referenced) is { } other)
            return other.Length == 0
                || other == part
                || PartsBelow[part].Contains(other)
                || (part == "Files" && (referenced == typeof(TensorType) || referenced == typeof(TensorTypes)));
        string? ns = referenced.Namespace;
        return ns is null
            || !(ns == "Darkraise" || ns.StartsWith("Darkraise.", StringComparison.Ordinal))
            || SharedOutside.Contains(ns)
            || Outside.GetValueOrDefault(part, []).Contains(ns)
            || Failures.Contains(referenced);
    }

    // The folder below Inference, "" for the public classes at its top, null for everything else.
    private static string? PartOf(Type type) =>
        type.Namespace switch
        {
            null => null,
            Root => "",
            string ns when ns.StartsWith(Root + ".", StringComparison.Ordinal) => ns[(Root.Length + 1)..].Split('.')[0],
            _ => null,
        };
}

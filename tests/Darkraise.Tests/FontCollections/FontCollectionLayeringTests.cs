using Darkraise.Imaging;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Darkraise.Text.FontCollections;
using Xunit;

namespace Darkraise.Tests.FontCollections;

/// <summary>
/// The font collection names only the BCL, <c>Darkraise.IO</c>, the text modules below it, itself and the file-format
/// failures.
/// </summary>
public sealed class FontCollectionLayeringTests
{
    private const string Collections = "Darkraise.Text.FontCollections";

    private static readonly Type[] Failures =
    [
        typeof(FileFormatException),
        typeof(MalformedFileException),
        typeof(UnsupportedFormatException),
        typeof(LimitExceededException),
    ];

    [Fact]
    public void The_module_names_only_the_layers_below_it()
    {
        Type[] types = [.. typeof(FontCollection).Assembly.GetTypes().Where(type => In(type.Namespace, Collections))];
        Assert.Contains(typeof(FontCollection), types);

        string[] convictions = [.. types.SelectMany(Convictions).Distinct().Order(StringComparer.Ordinal)];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void A_type_that_names_the_engine_is_convicted()
    {
        Assert.Contains(Convictions(typeof(ImageServer)), line => line.Contains("Darkraise.Imaging.", StringComparison.Ordinal));
    }

    private static IEnumerable<string> Convictions(Type type) =>
        IlTypeReferences
            .WithSignatures(type)
            .Where(referenced => !MayName(referenced))
            .Select(referenced => $"{type.FullName} -> {referenced.FullName}");

    private static bool MayName(Type type) =>
        !In(type.Namespace, "Darkraise")
        || In(type.Namespace, Collections)
        || In(type.Namespace, "Darkraise.Text.Fonts")
        || In(type.Namespace, "Darkraise.Text.Unicode")
        || In(type.Namespace, "Darkraise.Text.Shaping")
        || In(type.Namespace, "Darkraise.IO")
        || Failures.Contains(type);

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal));
}

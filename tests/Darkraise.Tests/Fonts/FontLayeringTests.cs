using Darkraise.Imaging;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// The font module names only the BCL, <c>Darkraise.IO</c>, itself and the file-format failures it throws, so it can
/// be used without the image engine or anything else of the framework.
/// </summary>
public sealed class FontLayeringTests
{
    private const string Fonts = "Darkraise.Text.Fonts";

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
        Type[] types = [.. typeof(FontFile).Assembly.GetTypes().Where(type => In(type.Namespace, Fonts))];
        Assert.Contains(typeof(FontFile), types);
        Assert.Contains(types, type => type.Namespace == Fonts + ".Sfnt");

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
        || In(type.Namespace, Fonts)
        || In(type.Namespace, "Darkraise.IO")
        || Failures.Contains(type);

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal));
}

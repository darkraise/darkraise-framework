using Darkraise.Imaging;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Darkraise.Pdf;
using Xunit;

namespace Darkraise.Tests.Pdf;

/// <summary>The reader of PDF files needs nothing of the framework but bytes, their unpacking, fonts, their
/// shaping, the order of characters, colours, the codecs of pictures, the canvas and the failures of files.</summary>
public sealed class PdfLayeringTests
{
    private static readonly Type[] Failures =
    [
        typeof(FileFormatException),
        typeof(MalformedFileException),
        typeof(LimitExceededException),
        typeof(UnsupportedFormatException),
        typeof(ImagingException),
    ];

    [Fact]
    public void The_reader_names_only_what_it_reads_and_draws_with()
    {
        Type[] types = [.. typeof(PdfDocument).Assembly.GetTypes().Where(type => In(type, "Darkraise.Pdf"))];
        Assert.NotEmpty(types);

        string[] convictions =
        [
            .. types
                .SelectMany(type =>
                    IlTypeReferences
                        .WithSignatures(type)
                        .Where(referenced =>
                            !MayName(referenced) && !(In(type, "Darkraise.Pdf.Ocr") && In(referenced, "Darkraise.Ocr"))
                        )
                        .Select(referenced => $"{type.FullName} -> {referenced.FullName}")
                )
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    private static bool MayName(Type type) =>
        !In(type, "Darkraise")
        || In(type, "Darkraise.Pdf")
        || In(type, "Darkraise.IO")
        || In(type, "Darkraise.Text.Fonts")
        || In(type, "Darkraise.Text.Unicode")
        || In(type, "Darkraise.Text.Shaping")
        || In(type, "Darkraise.Imaging.Color")
        || In(type, "Darkraise.Imaging.Pixels")
        || In(type, "Darkraise.Imaging.Primitives")
        || In(type, "Darkraise.Imaging.Codecs")
        || In(type, "Darkraise.Graphics")
        || Failures.Contains(type);

    private static bool In(Type type, string root) =>
        type.Namespace is { } name && (name == root || name.StartsWith(root + ".", StringComparison.Ordinal));
}

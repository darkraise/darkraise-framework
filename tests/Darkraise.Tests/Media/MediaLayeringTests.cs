using Darkraise.Imaging;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Darkraise.Media;
using Xunit;

namespace Darkraise.Tests.Media;

/// <summary>The containers need nothing of the framework but bytes and the failures of files, and know no decoder.</summary>
public sealed class MediaLayeringTests
{
    private static readonly Type[] s_failures =
    [
        typeof(FileFormatException),
        typeof(MalformedFileException),
        typeof(LimitExceededException),
        typeof(UnsupportedFormatException),
        typeof(ImagingException),
    ];

    [Fact]
    public void The_containers_name_only_bytes_and_failures()
    {
        Type[] types = [.. typeof(MediaReader).Assembly.GetTypes().Where(type => In(type, "Darkraise.Media"))];
        Assert.NotEmpty(types);

        string[] convictions =
        [
            .. types
                .SelectMany(type =>
                    IlTypeReferences
                        .WithSignatures(type)
                        .Where(referenced =>
                            In(referenced, "Darkraise")
                            && !In(referenced, "Darkraise.Media")
                            && !In(referenced, "Darkraise.IO")
                            && !s_failures.Contains(referenced)
                        )
                        .Select(referenced => $"{type.FullName} -> {referenced.FullName}")
                )
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    private static bool In(Type type, string root) =>
        type.Namespace is { } name && (name == root || name.StartsWith(root + ".", StringComparison.Ordinal));
}

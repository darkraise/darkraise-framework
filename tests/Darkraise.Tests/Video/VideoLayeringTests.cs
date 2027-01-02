using Darkraise.Imaging;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Darkraise.Video;
using Xunit;

namespace Darkraise.Tests.Video;

/// <summary>The decoders need nothing of the framework but the containers, bytes, pictures with their colours, and the failures of files.</summary>
public sealed class VideoLayeringTests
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
    public void The_decoders_name_only_containers_and_pictures()
    {
        Type[] types = [.. typeof(VideoReader).Assembly.GetTypes().Where(type => In(type, "Darkraise.Video"))];
        Assert.NotEmpty(types);

        string[] convictions =
        [
            .. types
                .SelectMany(type =>
                    IlTypeReferences
                        .WithSignatures(type)
                        .Where(referenced =>
                            In(referenced, "Darkraise")
                            && !In(referenced, "Darkraise.Video")
                            && !In(referenced, "Darkraise.Media")
                            && !In(referenced, "Darkraise.IO")
                            && !In(referenced, "Darkraise.Imaging.Codecs")
                            && !In(referenced, "Darkraise.Imaging.Pixels")
                            && !In(referenced, "Darkraise.Imaging.Primitives")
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

using Darkraise.Imaging;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Darkraise.Transcoding;
using Xunit;

namespace Darkraise.Tests.Transcoding;

/// <summary>Transcoding needs nothing of the framework but the media modules, bytes, pictures, and the failures of files.</summary>
public sealed class TranscodingLayeringTests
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
    public void It_names_only_media_and_pictures()
    {
        Type[] types = [.. typeof(MediaTranscoder).Assembly.GetTypes().Where(type => In(type, "Darkraise.Transcoding"))];
        Assert.NotEmpty(types);

        string[] convictions =
        [
            .. types
                .SelectMany(type =>
                    IlTypeReferences
                        .WithSignatures(type)
                        .Where(referenced =>
                            In(referenced, "Darkraise")
                            && !In(referenced, "Darkraise.Transcoding")
                            && !In(referenced, "Darkraise.Audio")
                            && !In(referenced, "Darkraise.Video")
                            && !In(referenced, "Darkraise.Media")
                            && !In(referenced, "Darkraise.IO")
                            && !In(referenced, "Darkraise.Imaging.Codecs")
                            && !In(referenced, "Darkraise.Imaging.Pixels")
                            && !In(referenced, "Darkraise.Imaging.Primitives")
                            && !In(referenced, "Darkraise.Imaging.Resampling")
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

using Darkraise.Documents.Epub;
using Xunit;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubNamespaceTests
{
    [Fact]
    public void NoTypeRemainsUnderTextEpub()
    {
        string[] left =
        [
            .. typeof(EpubReader)
                .Assembly.GetTypes()
                .Where(type =>
                    type.Namespace is { } name
                    && (name == "Darkraise.Text.Epub" || name.StartsWith("Darkraise.Text.Epub.", StringComparison.Ordinal))
                )
                .Select(type => type.FullName!),
        ];

        Assert.Empty(left);
        Assert.Equal("Darkraise.Documents.Epub", typeof(EpubReader).Namespace);
    }
}

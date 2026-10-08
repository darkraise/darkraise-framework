using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class DocumentAdoptionGuardTests
{
    [Fact]
    public async Task ASuccessfulRegistrationReturnsTheDocumentAndClosesNothing()
    {
        var surface = new FakeDocumentSurface();
        var document = new EditorDocument(surface, "a.png", post: a => a());

        var registered = await DocumentAdoptionGuard.RegisterAsync(surface, () => document);

        Assert.Same(document, registered);
        Assert.Equal(0, surface.CloseCount);
    }

    [Fact]
    public async Task AThrowingRegistrationClosesTheDocumentOnceAndRethrows()
    {
        var surface = new FakeDocumentSurface();
        var failure = new InvalidOperationException("registration failed");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DocumentAdoptionGuard.RegisterAsync(surface, () => throw failure)
        );

        Assert.Same(failure, thrown);
        Assert.Equal(1, surface.CloseCount);
    }

    [Fact]
    public async Task AFailingCloseNeverReplacesTheOriginalException()
    {
        var surface = new FakeDocumentSurface { CloseThrows = new IOException("close failed") };
        var failure = new InvalidOperationException("registration failed");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DocumentAdoptionGuard.RegisterAsync(surface, () => throw failure)
        );

        Assert.Same(failure, thrown);
        Assert.Equal(1, surface.CloseCount);
    }
}

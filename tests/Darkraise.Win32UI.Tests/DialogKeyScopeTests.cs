namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Enter and Escape are the two keys a dialog acts on. One nothing claims stops at the topmost
/// focus scope, and with nothing focused it starts there, so it can never act on what lies
/// behind an open modal. Every other key keeps the unbounded bubble.
/// </summary>
[Collection("ThemeManager")]
public class DialogKeyScopeTests
{
    public DialogKeyScopeTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkA = 0x41;

    private sealed class KeyProbe : ContainerControl
    {
        public bool ShouldHandle;
        public readonly List<int> Keys = [];

        public KeyProbe() => Focusable = true;

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return ShouldHandle;
        }
    }

    private sealed class ProbeWindow : Window
    {
        public readonly List<int> Keys = [];

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return false;
        }
    }

    private static (ProbeWindow Window, InputRouter Router) Wire()
    {
        var window = new ProbeWindow { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    private static (KeyProbe Scope, KeyProbe Inner) OpenScope(ProbeWindow window, InputRouter router)
    {
        var scope = new KeyProbe();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        var inner = new KeyProbe();
        scope.Add(inner);
        window.Add(scope);
        router.PushFocusScope(scope);
        router.SetFocus(inner);
        return (scope, inner);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WithNothingFocused_TheKeyReachesTheWindow(int key)
    {
        var (window, router) = Wire();

        router.HandleKeyDown(key);

        Assert.Equal(new[] { key }, window.Keys);
    }

    [Fact]
    public void WithNothingFocused_AnyOtherKeyIsStillDropped()
    {
        var (window, router) = Wire();

        Assert.False(router.HandleKeyDown(VkA));

        Assert.Empty(window.Keys);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void InsideAScope_TheKeyStopsAtTheScope(int key)
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);

        Assert.False(router.HandleKeyDown(key));

        Assert.Equal(new[] { key }, inner.Keys);
        Assert.Equal(new[] { key }, scope.Keys);
        Assert.Empty(window.Keys);
    }

    [Fact]
    public void InsideAScope_AnyOtherKeyStillReachesTheWindow()
    {
        var (window, router) = Wire();
        OpenScope(window, router);

        router.HandleKeyDown(VkA);

        Assert.Equal(new[] { VkA }, window.Keys);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WithFocusStrandedOutsideTheScope_TheKeyStartsAtTheScope(int key)
    {
        var (window, router) = Wire();
        var outside = new KeyProbe();
        window.Add(outside);
        var (scope, _) = OpenScope(window, router);
        router.SetFocus(outside);

        router.HandleKeyDown(key);

        Assert.Empty(outside.Keys);
        Assert.Equal(new[] { key }, scope.Keys);
        Assert.Empty(window.Keys);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WithNothingFocusedAndAScopeOpen_TheKeyStartsAtTheScope(int key)
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);
        router.SetFocus(null);

        router.HandleKeyDown(key);

        Assert.Empty(inner.Keys);
        Assert.Equal(new[] { key }, scope.Keys);
        Assert.Empty(window.Keys);
    }

    [Fact]
    public void InsideADetachedRoot_EnterEndsAtThatRoot()
    {
        var (window, router) = Wire();
        var root = new KeyProbe();
        var inner = new KeyProbe();
        root.Add(inner);
        router.SetFocus(inner);

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(new[] { VkReturn }, root.Keys);
        Assert.Empty(window.Keys);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void InsideADetachedRootWithAScopeOpen_TheKeyEndsAtThatRoot(int key)
    {
        var (window, router) = Wire();
        var (scope, _) = OpenScope(window, router);
        var root = new KeyProbe();
        var inner = new KeyProbe();
        root.Add(inner);
        router.SetFocus(inner);

        Assert.False(router.HandleKeyDown(key));

        Assert.Equal(new[] { key }, inner.Keys);
        Assert.Equal(new[] { key }, root.Keys);
        Assert.Empty(scope.Keys);
        Assert.Empty(window.Keys);
    }

    [Fact]
    public void AControlThatClaimsEnter_StopsTheBubble()
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);
        inner.ShouldHandle = true;

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Empty(scope.Keys);
    }

    [Fact]
    public void HandleEnter_BubblesFromTheStartItIsGiven()
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);
        scope.ShouldHandle = true;

        Assert.True(router.HandleEnter(inner));

        Assert.Equal(new[] { VkReturn }, scope.Keys);
    }
}
